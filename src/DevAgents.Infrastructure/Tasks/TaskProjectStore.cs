// -----------------------------------------------------------------------
// <copyright file="TaskProjectStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Workspaces;

using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Tasks;

[Singleton<ITaskProjectStore>]
public sealed partial class TaskProjectStore : ITaskProjectStore
{
    private readonly string _root;

    private readonly FileLockOptions _fileLockOptions;

    public TaskProjectStore(IOptions<FileLockOptions>? fileLockOptions = null)
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevAgents", "tasks"),
            fileLockOptions?.Value)
    {
    }

    internal TaskProjectStore(string root, FileLockOptions? fileLockOptions = null)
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
        var path = ProjectStoragePaths.TaskStateFile(checkout);
        if (!File.Exists(path))
        {
            if (File.Exists(PathFor(projectStateId, project)))
            {
                var migration = await ClaimAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
                await migration.DisposeAsync().ConfigureAwait(false);
                return await ReadCoreAsync(path, projectStateId, project, cancellationToken).ConfigureAwait(false);
            }

            return TaskProjectData.Empty(projectStateId, project);
        }

        var (data, isLegacy) = await ReadDocumentWithLegacyFlagAsync(path, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        if (isLegacy)
        {
            var migration = await ClaimAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
            await migration.DisposeAsync().ConfigureAwait(false);
            return await ReadCoreAsync(path, projectStateId, project, cancellationToken).ConfigureAwait(false);
        }

        return await ResolveInterruptedPreparationsAsync(path, projectStateId, project, data, cancellationToken)
            .ConfigureAwait(false);
    }

    internal async Task<TaskProjectData> ReadAsync(Guid workspaceId, RepositoryIdentity project, CancellationToken cancellationToken)
    {
        var path = PathFor(workspaceId, project);
        if (!File.Exists(path))
        {
            return TaskProjectData.Empty(workspaceId, project);
        }

        var (data, isLegacy) = await ReadDocumentWithLegacyFlagAsync(path, workspaceId, project, cancellationToken)
            .ConfigureAwait(false);
        if (isLegacy)
        {
            var migration = await ClaimAsync(workspaceId, project, cancellationToken).ConfigureAwait(false);
            await migration.DisposeAsync().ConfigureAwait(false);
            return await ReadCoreAsync(path, workspaceId, project, cancellationToken).ConfigureAwait(false);
        }

        return await ResolveInterruptedPreparationsAsync(path, workspaceId, project, data, cancellationToken)
            .ConfigureAwait(false);
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The configured asynchronous lifetime disposes any acquired claim, including on early return.")]
    private static async Task<TaskProjectData> ResolveInterruptedPreparationsAsync(string path, Guid workspaceId,
        RepositoryIdentity project, TaskProjectData data, CancellationToken cancellationToken)
    {
        if (data.Preparations.All(item => item.Status != PreparationStatus.Preparing))
        {
            return data;
        }

        ProjectStoragePaths.RequireOrdinaryFile(path + ".lock");
        var claim = TryAcquireRead(path + ".lock");
        await using var lifetime = (claim ?? Stream.Null).ConfigureAwait(false);
        if (claim is null)
        {
            // An active claimant still owns the preparing operation.
            return data;
        }

        data = await ReadDocumentAsync(path, workspaceId, project, cancellationToken).ConfigureAwait(false);
        return data with
        {
            Preparations = data.Preparations.Select(item => item.Status == PreparationStatus.Preparing
                ? item with { Status = PreparationStatus.Interrupted, Diagnostic = "The preparation was interrupted. Retry it.", }
                : item).ToArray(),
        };
    }

    private static async Task<TaskProjectData> ReadCoreAsync(string path, Guid workspaceId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        var data = await ReadDocumentAsync(path, workspaceId, project, cancellationToken).ConfigureAwait(false);
        return await ResolveInterruptedPreparationsAsync(path, workspaceId, project, data, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<ITaskProjectClaim> ClaimAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken)
    {
        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);
        return await ClaimCoreAsync(ProjectStoragePaths.TaskStateFile(checkout), projectStateId, project, checkout,
            PathFor(projectStateId, project),
            cancellationToken)
            .ConfigureAwait(false);
    }

    internal Task<ITaskProjectClaim> ClaimAsync(in Guid workspaceId, RepositoryIdentity project, in CancellationToken cancellationToken)
    {
        return ClaimCoreAsync(PathFor(workspaceId, project), workspaceId, project, null, null, cancellationToken);
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The returned ProjectClaim owns the stream; the failure path disposes it.")]
    private async Task<ITaskProjectClaim> ClaimCoreAsync(string path, Guid workspaceId, RepositoryIdentity project, string? checkout,
        string? legacy, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        ProjectStoragePaths.RequireOrdinaryFile(path);
        ProjectStoragePaths.RequireOrdinaryFile(path + ".lock");
        var claim = await AcquireAsync(path + ".lock", cancellationToken).ConfigureAwait(false);
        try
        {
            if (checkout is not null)
            {
                await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, workspaceId, project, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (legacy is not null && !File.Exists(path) && File.Exists(legacy))
            {
                await MigrateAsync(legacy, path, workspaceId, project, cancellationToken).ConfigureAwait(false);
            }

            var (data, isLegacy) = await ReadDocumentWithLegacyFlagAsync(path, workspaceId, project, cancellationToken)
                .ConfigureAwait(false);
            if (isLegacy)
            {
                await WriteMigrationAsync(path, data, cancellationToken).ConfigureAwait(false);
            }

            return new ProjectClaim(path, claim, data, checkout);
        }
        catch
        {
            await claim.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task MigrateAsync(string source, string destination, Guid projectStateId, RepositoryIdentity project,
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
            await ReadDocumentAsync(temporary, projectStateId, project, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, destination);
        }
        finally
        {
            File.Delete(temporary);
        }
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

    private async Task<FileStream> AcquireAsync(string path, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException)
            {
                await Task.Delay(_fileLockOptions.ProjectStoreRetryDelay, cancellationToken).ConfigureAwait(false);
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

    private static async Task<TaskProjectData> ReadDocumentAsync(string path, Guid workspaceId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        var (data, _) = await ReadDocumentWithLegacyFlagAsync(path, workspaceId, project, cancellationToken).ConfigureAwait(false);
        return data;
    }

    private static async Task<(TaskProjectData Data, bool IsLegacy)> ReadDocumentWithLegacyFlagAsync(string path, Guid workspaceId,
        RepositoryIdentity project, CancellationToken cancellationToken)
    {
        ProjectStoragePaths.RequireOrdinaryFile(path);
        if (!File.Exists(path))
        {
            return (TaskProjectData.Empty(workspaceId, project), false);
        }

        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
            4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var lifetime = stream.ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schemaVersion", out var version)
            || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var schema)
            || schema is not (2 or TaskProjectData.CURRENT_SCHEMA_VERSION))
        {
            throw new InvalidDataException("Task state uses an unsupported schema. The existing file has been preserved.");
        }

        var isLegacy = schema == 2;
        var data = (isLegacy ? LegacyTaskState.UpgradeTaskState(root).Deserialize(TaskProjectJsonContext.Default.TaskProjectData)
                : root.Deserialize(TaskProjectJsonContext.Default.TaskProjectData))
            ?? throw new InvalidDataException("Task state is empty.");
        TaskProjectData.Validate(data, workspaceId, project);
        return (data, isLegacy);
    }

    private static async Task WriteMigrationAsync(string path, TaskProjectData data, CancellationToken cancellationToken)
    {
        var backup = path + ".v2";
        ProjectStoragePaths.RequireOrdinaryFile(backup);
        if (!File.Exists(backup))
        {
            var backupTemporary = backup + "." + Guid.NewGuid().ToString("N") + ".tmp";
            var backupMoved = false;
            try
            {
                File.Copy(path, backupTemporary);
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(backupTemporary, backup);
                backupMoved = true;
            }
            finally
            {
                if (!backupMoved)
                {
                    File.Delete(backupTemporary);
                }
            }
        }
        else
        {
            var sourceBytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            var backupBytes = await File.ReadAllBytesAsync(backup, cancellationToken).ConfigureAwait(false);
            if (!sourceBytes.AsSpan().SequenceEqual(backupBytes))
            {
                throw new InvalidDataException("The retained v2 Task state differs from the current migration source.");
            }
        }

        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var moved = false;
        try
        {
            var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough);
            await using (stream.ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(stream, data, TaskProjectJsonContext.Default.TaskProjectData, cancellationToken)
                    .ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, path, true);
            moved = true;
        }
        finally
        {
            if (!moved)
            {
                File.Delete(temporary);
            }
        }
    }

    private sealed class ProjectClaim(string path, FileStream claim, TaskProjectData data, string? checkout) : ITaskProjectClaim
    {
        public TaskProjectData Data { get; private set; } = data;

        public Task WriteAsync(TaskProjectData data, CancellationToken cancellationToken)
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
            if (checkout is not null)
            {
                await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
                await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, Data.WorkspaceId, Data.Project, cancellationToken)
                    .ConfigureAwait(false);
                await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);
            }

            if (data.Revision != Data.Revision)
            {
                throw new InvalidOperationException("Task state changed. Reopen the Project and retry.");
            }

            var replacement = data with { Revision = data.Revision + 1, };
            var current = await ReadDocumentAsync(path, Data.WorkspaceId, Data.Project, cancellationToken).ConfigureAwait(false);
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
            await ProjectStoragePaths.WriteAtomicAsync(path, (stream, token) =>
                JsonSerializer.SerializeAsync(stream, replacement, TaskProjectJsonContext.Default.TaskProjectData, token),
                true, cancellationToken).ConfigureAwait(false);
            Data = replacement;
        }

        public ValueTask DisposeAsync()
        {
            return claim.DisposeAsync();
        }
    }
}