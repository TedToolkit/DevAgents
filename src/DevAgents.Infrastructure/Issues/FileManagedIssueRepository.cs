// -----------------------------------------------------------------------
// <copyright file="FileManagedIssueRepository.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Issues;
using DevAgents.Application.Workspaces;
using DevAgents.Infrastructure.Persistence;
using DevAgents.Infrastructure.Workspaces;

using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Issues;

[Singleton<IManagedIssueRepository>]
public sealed class FileManagedIssueRepository(IOptions<FileLockOptions>? fileLockOptions = null) : IManagedIssueRepository
{
    private readonly FileLockOptions _fileLockOptions = fileLockOptions?.Value ?? new();

    private readonly FileStatCache<IssueIndexDocument> _indexCache = new();

    private readonly ProjectShardStore<int, ManagedIssue> _issues = new(
        ManagedProjectJsonContext.Default.ManagedIssue, item => item.Id, ProjectStoragePaths.IssueItemFile,
        "Managed Issue", id => FormattableString.Invariant($"#{id}"));

    private readonly ProjectShardStore<int, ManagedReview> _reviews = new(
        ManagedProjectJsonContext.Default.ManagedReview, item => item.Id, ProjectStoragePaths.IssueReviewFile,
        "Managed Review", id => FormattableString.Invariant($"!{id}"));

    private readonly ConcurrentDictionary<(string Checkout, Guid ProjectStateId, RepositoryIdentity Project),
        Lazy<Task<ManagedProjectData>>> _inFlightReads = [];

    public bool AreEquivalent(ManagedProjectData left, ManagedProjectData right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left.Revision != right.Revision
            || left.LastIssueId != right.LastIssueId
            || left.LastReviewId != right.LastReviewId
            || left.Issues.Count != right.Issues.Count
            || left.Reviews.Count != right.Reviews.Count
            || left.ProjectStateId != right.ProjectStateId
            || left.Project != right.Project)
        {
            return false;
        }

        return JsonSerializer.SerializeToUtf8Bytes(left, ManagedProjectJsonContext.Default.ManagedProjectData)
            .AsSpan()
            .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(right, ManagedProjectJsonContext.Default.ManagedProjectData));
    }

    public async Task<ManagedProjectData> ReadAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken)
    {
        var key = (WorkspacePaths.Resolve(checkout, "."), projectStateId, project);
        var entry = _inFlightReads.GetOrAdd(
            key,
            k => new(() => ReadInternalAsync(k.ProjectStateId, k.Project, k.Checkout), LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            return await entry.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _inFlightReads.TryRemove(new KeyValuePair<(string, Guid, RepositoryIdentity), Lazy<Task<ManagedProjectData>>>(key, entry));
        }
    }

    private async Task<ManagedProjectData> ReadInternalAsync(Guid projectStateId, RepositoryIdentity project, string checkout)
    {
        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, CancellationToken.None).ConfigureAwait(false);
        await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, projectStateId, project, CancellationToken.None)
            .ConfigureAwait(false);
        var indexPath = ProjectStoragePaths.IssueIndexFile(checkout);
        var legacyPath = ProjectStoragePaths.IssueLegacyStateFile(checkout);
        if (!File.Exists(indexPath) && File.Exists(legacyPath))
        {
            var unitOfWork = await BeginUnitOfWorkAsync(projectStateId, project, checkout, CancellationToken.None).ConfigureAwait(false);
            await unitOfWork.DisposeAsync().ConfigureAwait(false);
        }

        return await ReadShardedSnapshotAsync(checkout, projectStateId, project, CancellationToken.None).ConfigureAwait(false);
    }

    public async Task<ManagedIssue?> FindIssueAsync(Guid projectStateId, RepositoryIdentity project, string checkout, int issueId,
        CancellationToken cancellationToken)
    {
        if (issueId <= 0)
        {
            return null;
        }

        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        var indexPath = ProjectStoragePaths.IssueIndexFile(checkout);
        var legacyPath = ProjectStoragePaths.IssueLegacyStateFile(checkout);
        if (!File.Exists(indexPath) && File.Exists(legacyPath))
        {
            var unitOfWork = await BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
            await unitOfWork.DisposeAsync().ConfigureAwait(false);
        }

        var directory = ProjectStoragePaths.SubdirectoryFor(checkout, "issues");
        var commitLock = await ProjectStoreFiles.AcquireSharedCommitAsync(directory, _fileLockOptions.ProjectStoreRetryDelay,
            cancellationToken).ConfigureAwait(false);
        await using var commitLifetime = commitLock.ConfigureAwait(false);
        var index = await ReadIndexAsync(indexPath, projectStateId, project, cancellationToken).ConfigureAwait(false);
        if (index?.IssueIds.Contains(issueId) != true)
        {
            return null;
        }

        return await _issues.ReadAsync(checkout, issueId, cancellationToken, useCache: false).ConfigureAwait(false);
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The returned UnitOfWork owns the lock stream.")]
    public async Task<IManagedIssueUnitOfWork> BeginUnitOfWorkAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken)
    {
        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);
        var directory = ProjectStoragePaths.SubdirectoryFor(checkout, "issues");
        Directory.CreateDirectory(directory);
        var legacyPath = ProjectStoragePaths.IssueLegacyStateFile(checkout);
        var lockPath = legacyPath + ".lock";
        ProjectStoragePaths.RequireOrdinaryFile(legacyPath);
        ProjectStoragePaths.RequireOrdinaryFile(lockPath);
        var claim = await ProjectStoreFiles.AcquireExclusiveAsync(lockPath, _fileLockOptions.ProjectStoreRetryDelay, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, projectStateId, project, cancellationToken)
                .ConfigureAwait(false);
            var indexPath = ProjectStoragePaths.IssueIndexFile(checkout);
            if (!File.Exists(indexPath) && File.Exists(legacyPath))
            {
                await MigrateLegacyAsync(checkout, legacyPath, projectStateId, project, _fileLockOptions.ProjectStoreRetryDelay,
                    cancellationToken).ConfigureAwait(false);
            }

            var data = await ReadShardedSnapshotAsync(checkout, projectStateId, project, cancellationToken).ConfigureAwait(false);
            return new IssueUnitOfWork(this, claim, data, checkout, _fileLockOptions.ProjectStoreRetryDelay);
        }
        catch
        {
            await claim.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task MigrateLegacyAsync(string checkout, string legacyPath, Guid projectStateId, RepositoryIdentity project,
        TimeSpan retryDelay, CancellationToken cancellationToken)
    {
        var legacy = await ReadLegacyAsync(legacyPath, projectStateId, project, cancellationToken).ConfigureAwait(false);
        var backupPath = legacyPath + ".v1";
        ProjectStoragePaths.RequireOrdinaryFile(backupPath);
        if (!File.Exists(backupPath))
        {
            var backupBytes = await File.ReadAllBytesAsync(legacyPath, cancellationToken).ConfigureAwait(false);
            await ProjectStoragePaths.WriteAtomicAsync(backupPath, backupBytes, false, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var sourceBytes = await File.ReadAllBytesAsync(legacyPath, cancellationToken).ConfigureAwait(false);
            var backupBytes = await File.ReadAllBytesAsync(backupPath, cancellationToken).ConfigureAwait(false);
            if (!sourceBytes.AsSpan().SequenceEqual(backupBytes))
            {
                throw new InvalidDataException("The retained v1 Issue state differs from the current migration source.");
            }
        }

        var directory = ProjectStoragePaths.SubdirectoryFor(checkout, "issues");
        var commitLock = await ProjectStoreFiles.AcquireExclusiveAsync(ProjectStoragePaths.CommitLockFile(directory),
            retryDelay, cancellationToken).ConfigureAwait(false);
        await using (commitLock.ConfigureAwait(false))
        {
            await WriteShardedAsync(checkout, null, legacy, cancellationToken).ConfigureAwait(false);
        }

        File.Delete(legacyPath);
    }

    private static async Task<ManagedProjectData> ReadLegacyAsync(string path, Guid projectStateId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        var state = await ProjectStoreFiles.ReadJsonAsync(path, ManagedProjectJsonContext.Default.ManagedProjectData,
            "Managed Project object state is empty.", cancellationToken).ConfigureAwait(false);
        state.Validate(projectStateId, project);
        return state;
    }

    private async Task<ManagedProjectData> ReadShardedSnapshotAsync(string checkout, Guid projectStateId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        var directory = ProjectStoragePaths.SubdirectoryFor(checkout, "issues");
        var commitLock = await ProjectStoreFiles.AcquireSharedCommitAsync(directory, _fileLockOptions.ProjectStoreRetryDelay,
            cancellationToken).ConfigureAwait(false);
        await using var commitLifetime = commitLock.ConfigureAwait(false);
        return await ReadShardedCoreAsync(checkout, projectStateId, project, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ManagedProjectData> ReadShardedCoreAsync(string checkout, Guid projectStateId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        var indexPath = ProjectStoragePaths.IssueIndexFile(checkout);
        var index = await ReadIndexAsync(indexPath, projectStateId, project, cancellationToken).ConfigureAwait(false);
        if (index is null)
        {
            return ManagedProjectData.Empty(projectStateId, project);
        }

        var issuesRead = _issues.ReadAllAsync(checkout, index.IssueIds, cancellationToken);
        var reviewsRead = _reviews.ReadAllAsync(checkout, index.ReviewIds, cancellationToken);
        await Task.WhenAll(issuesRead, reviewsRead).ConfigureAwait(false);
        var issues = await issuesRead.ConfigureAwait(false);
        var reviews = await reviewsRead.ConfigureAwait(false);
        var state = new ManagedProjectData(1, index.ProjectStateId, index.Project, index.Revision, index.LastIssueId,
            index.LastReviewId, issues, reviews);
        try
        {
            state.Validate(projectStateId, project);
        }
        catch
        {
            _indexCache.Invalidate(indexPath);
            throw;
        }

        return state;
    }

    private async Task<IssueIndexDocument?> ReadIndexAsync(string indexPath, Guid projectStateId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        ProjectStoragePaths.RequireOrdinaryFile(indexPath);
        if (!File.Exists(indexPath))
        {
            _indexCache.Invalidate(indexPath);
            return null;
        }

        if (_indexCache.TryGet(indexPath, out var cachedIndex)
            && cachedIndex.ProjectStateId == projectStateId
            && cachedIndex.Project == project)
        {
            return cachedIndex;
        }

        var index = await ProjectStoreFiles.ReadJsonAsync(indexPath, ManagedProjectJsonContext.Default.IssueIndexDocument,
            "Managed Project index is empty.", cancellationToken).ConfigureAwait(false);
        if (index.SchemaVersion != IssueIndexDocument.CURRENT_SCHEMA_VERSION || index.ProjectStateId != projectStateId
            || index.Project != project || index.Revision < 0 || index.LastIssueId < 0 || index.LastReviewId < 0
            || index.IssueIds is null || index.ReviewIds is null
            || index.IssueIds.Distinct().Count() != index.IssueIds.Count
            || index.ReviewIds.Distinct().Count() != index.ReviewIds.Count)
        {
            _indexCache.Invalidate(indexPath);
            throw new InvalidDataException("Managed Project index state is invalid.");
        }

        _indexCache.Set(indexPath, index);
        return index;
    }

    private async Task WriteShardedAsync(string checkout, ManagedProjectData? previous, ManagedProjectData next,
        CancellationToken cancellationToken)
    {
        var itemsDirectory = ProjectStoragePaths.IssueItemsDirectory(checkout);
        var reviewsDirectory = ProjectStoragePaths.IssueReviewsDirectory(checkout);
        ProjectStoragePaths.RequireOrdinaryDirectory(itemsDirectory);
        ProjectStoragePaths.RequireOrdinaryDirectory(reviewsDirectory);
        Directory.CreateDirectory(itemsDirectory);
        Directory.CreateDirectory(reviewsDirectory);

        await _issues.WriteChangesAsync(checkout, previous?.Issues, next.Issues, cancellationToken).ConfigureAwait(false);
        await _reviews.WriteChangesAsync(checkout, previous?.Reviews, next.Reviews, cancellationToken).ConfigureAwait(false);

        var index = new IssueIndexDocument(IssueIndexDocument.CURRENT_SCHEMA_VERSION, next.ProjectStateId, next.Project, next.Revision,
            next.LastIssueId, next.LastReviewId, next.Issues.Select(item => item.Id).ToArray(),
            next.Reviews.Select(item => item.Id).ToArray());
        var indexPath = ProjectStoragePaths.IssueIndexFile(checkout);
        await ProjectStoreFiles.WriteIndexAsync(indexPath, index, ManagedProjectJsonContext.Default.IssueIndexDocument,
            _indexCache, cancellationToken).ConfigureAwait(false);
    }

    private sealed class IssueUnitOfWork(FileManagedIssueRepository owner, Stream claim, ManagedProjectData data,
        string checkout, TimeSpan retryDelay)
        : IManagedIssueUnitOfWork
    {
        public ManagedProjectData Data { get; private set; } = data;

        public async Task CommitAsync(ManagedProjectData data, CancellationToken cancellationToken)
        {
            await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
            await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, Data.ProjectStateId, Data.Project, cancellationToken)
                .ConfigureAwait(false);
            if (data.Revision != Data.Revision)
            {
                throw new InvalidOperationException("Managed Project state changed. Reopen the Project and retry.");
            }

            data.Validate(Data.ProjectStateId, Data.Project);
            data.ValidateTransition(Data);

            var directory = ProjectStoragePaths.SubdirectoryFor(checkout, "issues");
            var commitLock = await ProjectStoreFiles.AcquireExclusiveAsync(ProjectStoragePaths.CommitLockFile(directory),
                retryDelay, cancellationToken).ConfigureAwait(false);
            await using (commitLock.ConfigureAwait(false))
            {
                var current = await owner.ReadShardedCoreAsync(checkout, Data.ProjectStateId, Data.Project, cancellationToken)
                    .ConfigureAwait(false);
                if (current.Revision != Data.Revision || !Serialize(current).SequenceEqual(Serialize(Data)))
                {
                    throw new InvalidOperationException("Managed Project state changed outside its operation claim.");
                }

                var bytes = Serialize(data);
                if (bytes.SequenceEqual(Serialize(current)))
                {
                    return;
                }

                var replacement = data with { Revision = checked(data.Revision + 1), };
                await owner.WriteShardedAsync(checkout, current, replacement, cancellationToken).ConfigureAwait(false);
                Data = replacement;
            }
        }

        public ValueTask DisposeAsync()
        {
            return claim.DisposeAsync();
        }

        private static byte[] Serialize(ManagedProjectData data)
        {
            return JsonSerializer.SerializeToUtf8Bytes(data, ManagedProjectJsonContext.Default.ManagedProjectData);
        }
    }
}