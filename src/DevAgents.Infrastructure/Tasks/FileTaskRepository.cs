// -----------------------------------------------------------------------
// <copyright file="FileTaskRepository.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Workspaces;

using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Tasks;

[Singleton<ITaskRepository>]
public sealed partial class FileTaskRepository : ITaskRepository
{
    private readonly string _root;

    private readonly FileLockOptions _fileLockOptions;

    private readonly ConcurrentDictionary<string, CachedFile<TaskIndexDocument>> _indexCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, CachedFile<PreparedTask>> _taskCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, CachedFile<TaskPreparation>> _preparationCache = new(StringComparer.OrdinalIgnoreCase);

    private sealed record CachedFile<T>(long Length, long LastWriteUtcTicks, T Value);

    public FileTaskRepository(IOptions<FileLockOptions>? fileLockOptions = null)
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevAgents", "tasks"),
            fileLockOptions?.Value)
    {
    }

    internal FileTaskRepository(string root, FileLockOptions? fileLockOptions = null)
    {
        _root = Path.GetFullPath(root);
        _fileLockOptions = fileLockOptions ?? new();
    }

    public async Task<TaskProjectData> ReadAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken)
    {
        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        await EnsureShardedIfLegacyExistsAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        return await ReadCoreAsync(checkout, projectStateId, project, cancellationToken).ConfigureAwait(false);
    }

    public async Task<PreparedTask?> FindTaskAsync(Guid projectStateId, RepositoryIdentity project, string checkout, int taskId,
        CancellationToken cancellationToken)
    {
        if (taskId <= 0)
        {
            return null;
        }

        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        await EnsureShardedIfLegacyExistsAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);

        var directory = ProjectStoragePaths.SubdirectoryFor(checkout, "tasks");
        var commitLock = await AcquireSharedCommitLockIfExistsAsync(directory, _fileLockOptions.ProjectStoreRetryDelay,
            cancellationToken).ConfigureAwait(false);
        await using var commitLifetime = commitLock.ConfigureAwait(false);
        var index = await ReadIndexAsync(ProjectStoragePaths.TaskIndexFile(checkout), projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        if (index?.TaskIds.Contains(taskId) != true)
        {
            return null;
        }

        return await ReadTaskItemAsync(checkout, taskId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskPreparation?> FindPreparationAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        Guid preparationId, CancellationToken cancellationToken)
    {
        if (preparationId == Guid.Empty)
        {
            return null;
        }

        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        await EnsureShardedIfLegacyExistsAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);

        var directory = ProjectStoragePaths.SubdirectoryFor(checkout, "tasks");
        var commitLock = await AcquireSharedCommitLockIfExistsAsync(directory, _fileLockOptions.ProjectStoreRetryDelay,
            cancellationToken).ConfigureAwait(false);
        await using var commitLifetime = commitLock.ConfigureAwait(false);
        var index = await ReadIndexAsync(ProjectStoragePaths.TaskIndexFile(checkout), projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        if (index?.PreparationIds.Contains(preparationId) != true)
        {
            return null;
        }

        var preparation = await ReadPreparationItemAsync(checkout, preparationId, cancellationToken).ConfigureAwait(false);
        if (preparation.Status != PreparationStatus.Preparing)
        {
            return preparation;
        }

        var lockPath = ProjectStoragePaths.TaskStateFile(checkout) + ".lock";
        ProjectStoragePaths.RequireOrdinaryFile(lockPath);
        var claim = TryAcquireRead(lockPath);
        await using var lifetime = (claim ?? Stream.Null).ConfigureAwait(false);
        return claim is null
            ? preparation
            : preparation with
            {
                Status = PreparationStatus.Interrupted,
                Diagnostic = "The preparation was interrupted. Retry it.",
            };
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The returned TaskUnitOfWork owns the stream; the failure path disposes it.")]
    public async Task<ITaskUnitOfWork> BeginUnitOfWorkAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken)
    {
        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);
        var directory = ProjectStoragePaths.SubdirectoryFor(checkout, "tasks");
        Directory.CreateDirectory(directory);
        var legacyPath = ProjectStoragePaths.TaskStateFile(checkout);
        var lockPath = legacyPath + ".lock";
        var indexPath = ProjectStoragePaths.TaskIndexFile(checkout);
        ProjectStoragePaths.RequireOrdinaryFile(legacyPath);
        ProjectStoragePaths.RequireOrdinaryFile(lockPath);
        ProjectStoragePaths.RequireOrdinaryFile(indexPath);

        var claim = await AcquireAsync(lockPath, cancellationToken).ConfigureAwait(false);
        try
        {
            await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, projectStateId, project, cancellationToken)
                .ConfigureAwait(false);

            var globalLegacy = PathFor(projectStateId, project);
            if (!File.Exists(indexPath) && !File.Exists(legacyPath) && File.Exists(globalLegacy))
            {
                await MigrateGlobalLegacyAsync(globalLegacy, legacyPath, projectStateId, project, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!File.Exists(indexPath) && File.Exists(legacyPath))
            {
                await MigrateLocalLegacyToShardedAsync(checkout, legacyPath, projectStateId, project, cancellationToken)
                    .ConfigureAwait(false);
            }

            var data = await ReadShardedSnapshotAsync(checkout, projectStateId, project, cancellationToken).ConfigureAwait(false);
            return new TaskUnitOfWork(this, claim, data, checkout, _fileLockOptions.ProjectStoreRetryDelay);
        }
        catch
        {
            await claim.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task EnsureShardedIfLegacyExistsAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken)
    {
        var indexPath = ProjectStoragePaths.TaskIndexFile(checkout);
        var legacyPath = ProjectStoragePaths.TaskStateFile(checkout);
        if (File.Exists(indexPath) || (!File.Exists(legacyPath) && !File.Exists(PathFor(projectStateId, project))))
        {
            return;
        }

        var unitOfWork = await BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await unitOfWork.DisposeAsync().ConfigureAwait(false);
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The configured asynchronous lifetime disposes any acquired claim, including on early return.")]
    private async Task<TaskProjectData> ReadCoreAsync(string checkout, Guid workspaceId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        var data = await ReadShardedSnapshotAsync(checkout, workspaceId, project, cancellationToken).ConfigureAwait(false);
        if (data.Preparations.All(item => item.Status != PreparationStatus.Preparing))
        {
            return data;
        }

        var lockPath = ProjectStoragePaths.TaskStateFile(checkout) + ".lock";
        ProjectStoragePaths.RequireOrdinaryFile(lockPath);
        var claim = TryAcquireRead(lockPath);
        await using var lifetime = (claim ?? Stream.Null).ConfigureAwait(false);
        if (claim is null)
        {
            // An active claimant still owns the preparing operation.
            return data;
        }

        data = await ReadShardedSnapshotAsync(checkout, workspaceId, project, cancellationToken).ConfigureAwait(false);
        return data with
        {
            Preparations = data.Preparations.Select(item => item.Status == PreparationStatus.Preparing
                ? item with { Status = PreparationStatus.Interrupted, Diagnostic = "The preparation was interrupted. Retry it.", }
                : item).ToArray(),
        };
    }

    private async Task MigrateGlobalLegacyAsync(string source, string destination, Guid projectStateId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        ProjectStoragePaths.RequireOrdinaryFile(source);
        ProjectStoragePaths.RequireOrdinaryFile(source + ".lock");
        var claim = await AcquireAsync(source + ".lock", cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(source, temporary);
            _ = await ReadLegacyDocumentAsync(temporary, projectStateId, project, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, destination);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private async Task MigrateLocalLegacyToShardedAsync(string checkout, string legacyPath, Guid projectStateId,
        RepositoryIdentity project, CancellationToken cancellationToken)
    {
        var (data, schema) = await ReadLegacyDocumentAsync(legacyPath, projectStateId, project, cancellationToken).ConfigureAwait(false);
        var backup = FormattableString.Invariant($"{legacyPath}.v{schema}");
        ProjectStoragePaths.RequireOrdinaryFile(backup);
        if (!File.Exists(backup))
        {
            var backupBytes = await File.ReadAllBytesAsync(legacyPath, cancellationToken).ConfigureAwait(false);
            await ProjectStoragePaths.WriteAtomicAsync(backup, backupBytes, false, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var sourceBytes = await File.ReadAllBytesAsync(legacyPath, cancellationToken).ConfigureAwait(false);
            var backupBytes = await File.ReadAllBytesAsync(backup, cancellationToken).ConfigureAwait(false);
            if (!sourceBytes.AsSpan().SequenceEqual(backupBytes))
            {
                throw new InvalidDataException(
                    FormattableString.Invariant($"The retained v{schema} Task state differs from the current migration source."));
            }
        }

        var directory = ProjectStoragePaths.SubdirectoryFor(checkout, "tasks");
        var commitLock = await AcquireExclusiveLockAsync(ProjectStoragePaths.CommitLockFile(directory),
            _fileLockOptions.ProjectStoreRetryDelay, cancellationToken).ConfigureAwait(false);
        await using (commitLock.ConfigureAwait(false))
        {
            await WriteShardedAsync(checkout, null, data, cancellationToken).ConfigureAwait(false);
        }

        File.Delete(legacyPath);
    }

    private static FileStream? TryAcquireRead(string path)
    {
        try
        {
            return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private Task<FileStream> AcquireAsync(string path, in CancellationToken cancellationToken)
    {
        return AcquireExclusiveLockAsync(path, _fileLockOptions.ProjectStoreRetryDelay, cancellationToken);
    }

    private static async Task<FileStream> AcquireExclusiveLockAsync(string path, TimeSpan retryDelay, CancellationToken cancellationToken)
    {
        ProjectStoragePaths.RequireOrdinaryFile(path);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException)
            {
                await Task.Delay(retryDelay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static async Task<Stream> AcquireSharedCommitLockIfExistsAsync(string directory, TimeSpan retryDelay,
        CancellationToken cancellationToken)
    {
        var path = ProjectStoragePaths.CommitLockFile(directory);
        ProjectStoragePaths.RequireOrdinaryFile(path);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(path))
            {
                return Stream.Null;
            }

            try
            {
                return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            }
            catch (FileNotFoundException)
            {
                return Stream.Null;
            }
            catch (DirectoryNotFoundException)
            {
                return Stream.Null;
            }
            catch (IOException)
            {
                await Task.Delay(retryDelay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private string PathFor(in Guid workspaceId, RepositoryIdentity project)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (workspaceId == Guid.Empty || project.RepositoryId <= 0 || !project.ApiBaseUri.IsAbsoluteUri)
        {
            throw new ArgumentException("A registered Workspace and Project identity are required.");
        }

        var identity = FormattableString.Invariant($"{project.Provider}|{project.ApiBaseUri.AbsoluteUri}|{project.RepositoryId}");
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        return Path.Combine(_root, workspaceId.ToString("N"), key + ".json");
    }

    private static async Task<(TaskProjectData Data, int Schema)> ReadLegacyDocumentAsync(string path, Guid workspaceId,
        RepositoryIdentity project, CancellationToken cancellationToken)
    {
        ProjectStoragePaths.RequireOrdinaryFile(path);
        if (!File.Exists(path))
        {
            return (TaskProjectData.Empty(workspaceId, project), TaskProjectData.CURRENT_SCHEMA_VERSION);
        }

        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        await using var lifetime = stream.ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schemaVersion", out var version)
            || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var schema)
            || schema is not (2 or TaskProjectData.CURRENT_SCHEMA_VERSION))
        {
            throw new InvalidDataException("Task state uses an unsupported schema. The existing file has been preserved.");
        }

        var data = (schema == 2 ? LegacyTaskState.UpgradeTaskState(root).Deserialize(TaskProjectJsonContext.Default.TaskProjectData)
                : root.Deserialize(TaskProjectJsonContext.Default.TaskProjectData))
            ?? throw new InvalidDataException("Task state is empty.");
        TaskProjectData.Validate(data, workspaceId, project);
        return (data, schema);
    }

    private async Task<TaskProjectData> ReadShardedSnapshotAsync(string checkout, Guid workspaceId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        var directory = ProjectStoragePaths.SubdirectoryFor(checkout, "tasks");
        var commitLock = await AcquireSharedCommitLockIfExistsAsync(directory, _fileLockOptions.ProjectStoreRetryDelay,
            cancellationToken).ConfigureAwait(false);
        await using var commitLifetime = commitLock.ConfigureAwait(false);
        return await ReadShardedCoreAsync(checkout, workspaceId, project, cancellationToken).ConfigureAwait(false);
    }

    private async Task<TaskProjectData> ReadShardedCoreAsync(string checkout, Guid workspaceId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        var indexPath = ProjectStoragePaths.TaskIndexFile(checkout);
        var index = await ReadIndexAsync(indexPath, workspaceId, project, cancellationToken).ConfigureAwait(false);
        if (index is null)
        {
            return TaskProjectData.Empty(workspaceId, project);
        }

        var tasks = new PreparedTask[index.TaskIds.Count];
        if (index.TaskIds.Count > 0)
        {
            var options = new ParallelOptions()
            {
                CancellationToken = cancellationToken,
                MaxDegreeOfParallelism = 6,
            };
            await Parallel.ForEachAsync(Enumerable.Range(0, index.TaskIds.Count), options, async (i, token) =>
                tasks[i] = await ReadTaskItemAsync(checkout, index.TaskIds[i], token).ConfigureAwait(false)).ConfigureAwait(false);
        }

        var preparations = new TaskPreparation[index.PreparationIds.Count];
        if (index.PreparationIds.Count > 0)
        {
            var options = new ParallelOptions()
            {
                CancellationToken = cancellationToken,
                MaxDegreeOfParallelism = 6,
            };
            await Parallel.ForEachAsync(Enumerable.Range(0, index.PreparationIds.Count), options, async (i, token) =>
                preparations[i] = await ReadPreparationItemAsync(checkout, index.PreparationIds[i], token).ConfigureAwait(false))
                .ConfigureAwait(false);
        }

        var data = new TaskProjectData(TaskProjectData.CURRENT_SCHEMA_VERSION, index.WorkspaceId, index.Project, index.Revision,
            tasks, preparations, index.Inventories, index.IssueSnapshots, index.RevisionReceipts, index.TaskHighWater);
        try
        {
            TaskProjectData.Validate(data, workspaceId, project);
        }
        catch
        {
            _indexCache.TryRemove(indexPath, out _);
            throw;
        }

        return data;
    }

    private async Task<TaskIndexDocument?> ReadIndexAsync(string indexPath, Guid workspaceId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        ProjectStoragePaths.RequireOrdinaryFile(indexPath);
        var info = new FileInfo(indexPath);
        if (!info.Exists)
        {
            _indexCache.TryRemove(indexPath, out _);
            return null;
        }

        if (info.LinkTarget is null
            && _indexCache.TryGetValue(indexPath, out var cached)
            && cached.Length == info.Length
            && cached.LastWriteUtcTicks == info.LastWriteTimeUtc.Ticks)
        {
            var cachedIndex = cached.Value;
            if (cachedIndex.WorkspaceId == workspaceId && cachedIndex.Project == project)
            {
                return cachedIndex;
            }
        }

        var stream = new FileStream(indexPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        await using var lifetime = stream.ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schemaVersion", out var version)
            || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var schema)
            || schema != TaskIndexDocument.CURRENT_SCHEMA_VERSION)
        {
            _indexCache.TryRemove(indexPath, out _);
            throw new InvalidDataException("Task state uses an unsupported schema, identity or invalid index.");
        }

        var index = root.Deserialize(TaskProjectJsonContext.Default.TaskIndexDocument)
            ?? throw new InvalidDataException("Task index state is empty.");
        if (index.SchemaVersion != TaskIndexDocument.CURRENT_SCHEMA_VERSION || index.WorkspaceId != workspaceId
            || index.Project != project || index.Revision < 0 || index.TaskHighWater < 0
            || index.TaskIds is null || index.PreparationIds is null
            || index.Inventories is null || index.IssueSnapshots is null
            || index.TaskIds.Distinct().Count() != index.TaskIds.Count
            || index.PreparationIds.Distinct().Count() != index.PreparationIds.Count)
        {
            _indexCache.TryRemove(indexPath, out _);
            throw new InvalidDataException("Task state uses an unsupported schema, identity or invalid index.");
        }

        info.Refresh();
        if (info.Exists && info.LinkTarget is null)
        {
            _indexCache[indexPath] = new(info.Length, info.LastWriteTimeUtc.Ticks, index);
        }

        return index;
    }

    private async Task<PreparedTask> ReadTaskItemAsync(string checkout, int taskId, CancellationToken cancellationToken)
    {
        var itemPath = ProjectStoragePaths.TaskItemFile(checkout, taskId);
        if (!File.Exists(itemPath))
        {
            itemPath = ProjectStoragePaths.TaskArchiveItemFile(checkout, taskId);
            if (!File.Exists(itemPath))
            {
                throw new InvalidDataException(FormattableString.Invariant($"Task &{taskId} file is missing."));
            }
        }

        ProjectStoragePaths.RequireOrdinaryFile(itemPath);
        var info = new FileInfo(itemPath);
        if (info.Exists && info.LinkTarget is null
            && _taskCache.TryGetValue(itemPath, out var cached)
            && cached.Length == info.Length
            && cached.LastWriteUtcTicks == info.LastWriteTimeUtc.Ticks)
        {
            return cached.Value;
        }

        var task = await ReadJsonAsync(itemPath, TaskProjectJsonContext.Default.PreparedTask,
            "Task record is empty.", cancellationToken).ConfigureAwait(false);
        if (task.Id != taskId)
        {
            _taskCache.TryRemove(itemPath, out _);
            throw new InvalidDataException(FormattableString.Invariant($"Task &{taskId} identity mismatch."));
        }

        info.Refresh();
        if (info.Exists && info.LinkTarget is null)
        {
            _taskCache[itemPath] = new(info.Length, info.LastWriteTimeUtc.Ticks, task);
        }

        return task;
    }

    private async Task<TaskPreparation> ReadPreparationItemAsync(string checkout, Guid preparationId,
        CancellationToken cancellationToken)
    {
        var itemPath = ProjectStoragePaths.TaskPreparationFile(checkout, preparationId);
        if (!File.Exists(itemPath))
        {
            _preparationCache.TryRemove(itemPath, out _);
            throw new InvalidDataException(FormattableString.Invariant($"Preparation {preparationId:N} file is missing."));
        }

        ProjectStoragePaths.RequireOrdinaryFile(itemPath);
        var info = new FileInfo(itemPath);
        if (info.Exists && info.LinkTarget is null
            && _preparationCache.TryGetValue(itemPath, out var cached)
            && cached.Length == info.Length
            && cached.LastWriteUtcTicks == info.LastWriteTimeUtc.Ticks)
        {
            return cached.Value;
        }

        var preparation = await ReadJsonAsync(itemPath, TaskProjectJsonContext.Default.TaskPreparation,
            "Preparation record is empty.", cancellationToken).ConfigureAwait(false);
        if (preparation.Id != preparationId)
        {
            _preparationCache.TryRemove(itemPath, out _);
            throw new InvalidDataException(FormattableString.Invariant($"Preparation {preparationId:N} identity mismatch."));
        }

        info.Refresh();
        if (info.Exists && info.LinkTarget is null)
        {
            _preparationCache[itemPath] = new(info.Length, info.LastWriteTimeUtc.Ticks, preparation);
        }

        return preparation;
    }

    private static async Task<T> ReadJsonAsync<T>(string path, JsonTypeInfo<T> typeInfo, string emptyMessage,
        CancellationToken cancellationToken)
        where T : class
    {
        ProjectStoragePaths.RequireOrdinaryFile(path);
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        await using var lifetime = stream.ConfigureAwait(false);
        return await JsonSerializer.DeserializeAsync(stream, typeInfo, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException(emptyMessage);
    }

    private async Task WriteShardedAsync(string checkout, TaskProjectData? previous, TaskProjectData next,
        CancellationToken cancellationToken)
    {
        var itemsDirectory = ProjectStoragePaths.TaskItemsDirectory(checkout);
        var archiveDirectory = ProjectStoragePaths.TaskArchiveDirectory(checkout);
        var preparationsDirectory = ProjectStoragePaths.TaskPreparationsDirectory(checkout);
        ProjectStoragePaths.RequireOrdinaryDirectory(itemsDirectory);
        ProjectStoragePaths.RequireOrdinaryDirectory(archiveDirectory);
        ProjectStoragePaths.RequireOrdinaryDirectory(preparationsDirectory);
        Directory.CreateDirectory(itemsDirectory);
        Directory.CreateDirectory(archiveDirectory);
        Directory.CreateDirectory(preparationsDirectory);

        var previousTasks = previous?.Tasks.ToDictionary(item => item.Id) ?? [];
        foreach (var task in next.Tasks)
        {
            var itemPath = task.IsArchived
                ? ProjectStoragePaths.TaskArchiveItemFile(checkout, task.Id)
                : ProjectStoragePaths.TaskItemFile(checkout, task.Id);
            var alternatePath = task.IsArchived
                ? ProjectStoragePaths.TaskItemFile(checkout, task.Id)
                : ProjectStoragePaths.TaskArchiveItemFile(checkout, task.Id);
            var unchanged = previousTasks.TryGetValue(task.Id, out var prior)
                && ReferenceEquals(prior, task)
                && File.Exists(itemPath);
            if (!unchanged)
            {
                var nextBytes = JsonSerializer.SerializeToUtf8Bytes(task, TaskProjectJsonContext.Default.PreparedTask);
                if (prior is null
                    || !File.Exists(itemPath)
                    || !JsonSerializer.SerializeToUtf8Bytes(prior, TaskProjectJsonContext.Default.PreparedTask)
                        .AsSpan().SequenceEqual(nextBytes))
                {
                    await ProjectStoragePaths.WriteAtomicAsync(itemPath, nextBytes, true, cancellationToken).ConfigureAwait(false);
                    UpdateFileCache(_taskCache, itemPath, task);
                }
            }

            if (File.Exists(alternatePath))
            {
                ProjectStoragePaths.RequireOrdinaryFile(alternatePath);
                File.Delete(alternatePath);
                _taskCache.TryRemove(alternatePath, out _);
            }
        }

        var previousPreparations = previous?.Preparations.ToDictionary(item => item.Id) ?? [];
        foreach (var preparation in next.Preparations)
        {
            var prepPath = ProjectStoragePaths.TaskPreparationFile(checkout, preparation.Id);
            if (previousPreparations.TryGetValue(preparation.Id, out var prior)
                && ReferenceEquals(prior, preparation)
                && File.Exists(prepPath))
            {
                continue;
            }

            var nextBytes = JsonSerializer.SerializeToUtf8Bytes(preparation, TaskProjectJsonContext.Default.TaskPreparation);
            if (prior is null
                || !File.Exists(prepPath)
                || !JsonSerializer.SerializeToUtf8Bytes(prior, TaskProjectJsonContext.Default.TaskPreparation)
                    .AsSpan().SequenceEqual(nextBytes))
            {
                await ProjectStoragePaths.WriteAtomicAsync(prepPath, nextBytes, true, cancellationToken).ConfigureAwait(false);
                UpdateFileCache(_preparationCache, prepPath, preparation);
            }
        }

        var index = new TaskIndexDocument(TaskIndexDocument.CURRENT_SCHEMA_VERSION, next.WorkspaceId, next.Project, next.Revision,
            next.TaskHighWater, next.Tasks.Select(item => item.Id).ToArray(),
            next.Preparations.Select(item => item.Id).ToArray(),
            next.Inventories, next.IssueSnapshots, next.RevisionReceipts);
        var indexPath = ProjectStoragePaths.TaskIndexFile(checkout);
        await ProjectStoragePaths.WriteAtomicAsync(indexPath, (stream, token) =>
            JsonSerializer.SerializeAsync(stream, index, TaskProjectJsonContext.Default.TaskIndexDocument, token),
            true, cancellationToken).ConfigureAwait(false);
        UpdateFileCache(_indexCache, indexPath, index);
    }

    private static void UpdateFileCache<T>(ConcurrentDictionary<string, CachedFile<T>> cache, string path, T value)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.LinkTarget is not null)
        {
            return;
        }

        cache[path] = new(info.Length, info.LastWriteTimeUtc.Ticks, value);
    }

    private sealed class TaskUnitOfWork(FileTaskRepository owner, FileStream claim, TaskProjectData data,
        string checkout, TimeSpan retryDelay) : ITaskUnitOfWork
    {
        public TaskProjectData Data { get; private set; } = data;

        public Task CommitAsync(TaskProjectData data, CancellationToken cancellationToken)
        {
            return WriteCoreAsync(data, null, cancellationToken);
        }

        public Task AdmitAsync(VerifiedTaskAdmission admission, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(admission);
            return WriteCoreAsync(admission.Materialize(), admission, cancellationToken);
        }

        private async Task WriteCoreAsync(TaskProjectData data, VerifiedTaskAdmission? admission, CancellationToken cancellationToken)
        {
            await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
            await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, Data.WorkspaceId, Data.Project, cancellationToken)
                .ConfigureAwait(false);
            await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);

            if (data.Revision != Data.Revision)
            {
                throw new InvalidOperationException("Task state changed. Reopen the Project and retry.");
            }

            var replacement = data with { Revision = data.Revision + 1, };
            var directory = ProjectStoragePaths.SubdirectoryFor(checkout, "tasks");
            var commitLock = await AcquireExclusiveLockAsync(ProjectStoragePaths.CommitLockFile(directory), retryDelay, cancellationToken)
                .ConfigureAwait(false);
            await using (commitLock.ConfigureAwait(false))
            {
                var current = await owner.ReadShardedCoreAsync(checkout, Data.WorkspaceId, Data.Project, cancellationToken)
                    .ConfigureAwait(false);
                if (current.Revision != Data.Revision)
                {
                    throw new InvalidOperationException("Task state changed outside the operation claim.");
                }

                if (admission is null)
                {
                    VerifiedTaskAdmission.ValidateNonAdmission(current, replacement);
                }
                else
                {
                    admission.VerifyPrior(current);
                }

                TaskProjectData.Validate(replacement, Data.WorkspaceId, Data.Project);
                await owner.WriteShardedAsync(checkout, current, replacement, cancellationToken).ConfigureAwait(false);
                Data = replacement;
            }
        }

        public ValueTask DisposeAsync()
        {
            return claim.DisposeAsync();
        }
    }
}