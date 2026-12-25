// -----------------------------------------------------------------------
// <copyright file="FileManagedIssueRepository.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Issues;
using DevAgents.Application.Workspaces;
using DevAgents.Infrastructure.Workspaces;

using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Issues;

[Singleton<IManagedIssueRepository>]
public sealed class FileManagedIssueRepository(IOptions<FileLockOptions>? fileLockOptions = null) : IManagedIssueRepository
{
    private readonly FileLockOptions _fileLockOptions = fileLockOptions?.Value ?? new();

    public bool AreEquivalent(ManagedProjectData left, ManagedProjectData right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return ReferenceEquals(left, right)
            || JsonSerializer.SerializeToUtf8Bytes(left, ManagedProjectJsonContext.Default.ManagedProjectData)
                .AsSpan()
                .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(right, ManagedProjectJsonContext.Default.ManagedProjectData));
    }

    public async Task<ManagedProjectData> ReadAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken)
    {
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

        return await ReadShardedSnapshotAsync(checkout, projectStateId, project, cancellationToken).ConfigureAwait(false);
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
        var commitLock = await AcquireSharedCommitLockIfExistsAsync(directory, _fileLockOptions.ProjectStoreRetryDelay,
            cancellationToken).ConfigureAwait(false);
        await using var commitLifetime = commitLock.ConfigureAwait(false);
        var index = await ReadIndexAsync(indexPath, projectStateId, project, cancellationToken).ConfigureAwait(false);
        if (index?.IssueIds.Contains(issueId) != true)
        {
            return null;
        }

        var itemPath = ProjectStoragePaths.IssueItemFile(checkout, issueId);
        if (!File.Exists(itemPath))
        {
            throw new InvalidDataException(FormattableString.Invariant($"Managed Issue #{issueId} file is missing."));
        }

        var issue = await ReadJsonAsync(itemPath, ManagedProjectJsonContext.Default.ManagedIssue,
            "Managed Issue record is empty.", cancellationToken).ConfigureAwait(false);
        if (issue.Id != issueId)
        {
            throw new InvalidDataException(FormattableString.Invariant($"Managed Issue #{issueId} identity mismatch."));
        }

        return issue;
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
        var claim = await AcquireExclusiveLockAsync(lockPath, _fileLockOptions.ProjectStoreRetryDelay, cancellationToken)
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
            return new IssueUnitOfWork(claim, data, checkout, _fileLockOptions.ProjectStoreRetryDelay);
        }
        catch
        {
            await claim.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task MigrateLegacyAsync(string checkout, string legacyPath, Guid projectStateId, RepositoryIdentity project,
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
        var commitLock = await AcquireExclusiveLockAsync(ProjectStoragePaths.CommitLockFile(directory), retryDelay, cancellationToken)
            .ConfigureAwait(false);
        await using (commitLock.ConfigureAwait(false))
        {
            await WriteShardedAsync(checkout, null, legacy, cancellationToken).ConfigureAwait(false);
        }

        File.Delete(legacyPath);
    }

    private static async Task<ManagedProjectData> ReadLegacyAsync(string path, Guid projectStateId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        ProjectStoragePaths.RequireOrdinaryFile(path);
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        await using var lifetime = stream.ConfigureAwait(false);
        var state = await JsonSerializer.DeserializeAsync(stream, ManagedProjectJsonContext.Default.ManagedProjectData,
            cancellationToken).ConfigureAwait(false) ?? throw new InvalidDataException("Managed Project object state is empty.");
        state.Validate(projectStateId, project);
        return state;
    }

    private async Task<ManagedProjectData> ReadShardedSnapshotAsync(string checkout, Guid projectStateId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        var directory = ProjectStoragePaths.SubdirectoryFor(checkout, "issues");
        var commitLock = await AcquireSharedCommitLockIfExistsAsync(directory, _fileLockOptions.ProjectStoreRetryDelay,
            cancellationToken).ConfigureAwait(false);
        await using var commitLifetime = commitLock.ConfigureAwait(false);
        return await ReadShardedCoreAsync(checkout, projectStateId, project, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<ManagedProjectData> ReadShardedCoreAsync(string checkout, Guid projectStateId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        var indexPath = ProjectStoragePaths.IssueIndexFile(checkout);
        var index = await ReadIndexAsync(indexPath, projectStateId, project, cancellationToken).ConfigureAwait(false);
        if (index is null)
        {
            return ManagedProjectData.Empty(projectStateId, project);
        }

        var issues = new List<ManagedIssue>(index.IssueIds.Count);
        foreach (var issueId in index.IssueIds)
        {
            var itemPath = ProjectStoragePaths.IssueItemFile(checkout, issueId);
            if (!File.Exists(itemPath))
            {
                throw new InvalidDataException(FormattableString.Invariant($"Managed Issue #{issueId} file is missing."));
            }

            var issue = await ReadJsonAsync(itemPath, ManagedProjectJsonContext.Default.ManagedIssue,
                "Managed Issue record is empty.", cancellationToken).ConfigureAwait(false);
            if (issue.Id != issueId)
            {
                throw new InvalidDataException(FormattableString.Invariant($"Managed Issue #{issueId} identity mismatch."));
            }

            issues.Add(issue);
        }

        var reviews = new List<ManagedReview>(index.ReviewIds.Count);
        foreach (var reviewId in index.ReviewIds)
        {
            var reviewPath = ProjectStoragePaths.IssueReviewFile(checkout, reviewId);
            if (!File.Exists(reviewPath))
            {
                throw new InvalidDataException(FormattableString.Invariant($"Managed Review !{reviewId} file is missing."));
            }

            var review = await ReadJsonAsync(reviewPath, ManagedProjectJsonContext.Default.ManagedReview,
                "Managed Review record is empty.", cancellationToken).ConfigureAwait(false);
            if (review.Id != reviewId)
            {
                throw new InvalidDataException(FormattableString.Invariant($"Managed Review !{reviewId} identity mismatch."));
            }

            reviews.Add(review);
        }

        var state = new ManagedProjectData(1, index.ProjectStateId, index.Project, index.Revision, index.LastIssueId,
            index.LastReviewId, issues, reviews);
        state.Validate(projectStateId, project);
        return state;
    }

    private static async Task<IssueIndexDocument?> ReadIndexAsync(string indexPath, Guid projectStateId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        ProjectStoragePaths.RequireOrdinaryFile(indexPath);
        if (!File.Exists(indexPath))
        {
            return null;
        }

        var index = await ReadJsonAsync(indexPath, ManagedProjectJsonContext.Default.IssueIndexDocument,
            "Managed Project index is empty.", cancellationToken).ConfigureAwait(false);
        if (index.SchemaVersion != IssueIndexDocument.CURRENT_SCHEMA_VERSION || index.ProjectStateId != projectStateId
            || index.Project != project || index.Revision < 0 || index.LastIssueId < 0 || index.LastReviewId < 0
            || index.IssueIds is null || index.ReviewIds is null
            || index.IssueIds.Distinct().Count() != index.IssueIds.Count
            || index.ReviewIds.Distinct().Count() != index.ReviewIds.Count)
        {
            throw new InvalidDataException("Managed Project index state is invalid.");
        }

        return index;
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

    private static async Task WriteShardedAsync(string checkout, ManagedProjectData? previous, ManagedProjectData next,
        CancellationToken cancellationToken)
    {
        var itemsDirectory = ProjectStoragePaths.IssueItemsDirectory(checkout);
        var reviewsDirectory = ProjectStoragePaths.IssueReviewsDirectory(checkout);
        ProjectStoragePaths.RequireOrdinaryDirectory(itemsDirectory);
        ProjectStoragePaths.RequireOrdinaryDirectory(reviewsDirectory);
        Directory.CreateDirectory(itemsDirectory);
        Directory.CreateDirectory(reviewsDirectory);

        var previousIssues = previous?.Issues.ToDictionary(item => item.Id) ?? [];
        foreach (var issue in next.Issues)
        {
            var itemPath = ProjectStoragePaths.IssueItemFile(checkout, issue.Id);
            var nextBytes = JsonSerializer.SerializeToUtf8Bytes(issue, ManagedProjectJsonContext.Default.ManagedIssue);
            if (!previousIssues.TryGetValue(issue.Id, out var prior)
                || !File.Exists(itemPath)
                || !JsonSerializer.SerializeToUtf8Bytes(prior, ManagedProjectJsonContext.Default.ManagedIssue)
                    .AsSpan().SequenceEqual(nextBytes))
            {
                await ProjectStoragePaths.WriteAtomicAsync(itemPath, nextBytes, true, cancellationToken).ConfigureAwait(false);
            }
        }

        var previousReviews = previous?.Reviews.ToDictionary(item => item.Id) ?? [];
        foreach (var review in next.Reviews)
        {
            var reviewPath = ProjectStoragePaths.IssueReviewFile(checkout, review.Id);
            var nextBytes = JsonSerializer.SerializeToUtf8Bytes(review, ManagedProjectJsonContext.Default.ManagedReview);
            if (!previousReviews.TryGetValue(review.Id, out var prior)
                || !File.Exists(reviewPath)
                || !JsonSerializer.SerializeToUtf8Bytes(prior, ManagedProjectJsonContext.Default.ManagedReview)
                    .AsSpan().SequenceEqual(nextBytes))
            {
                await ProjectStoragePaths.WriteAtomicAsync(reviewPath, nextBytes, true, cancellationToken).ConfigureAwait(false);
            }
        }

        var index = new IssueIndexDocument(IssueIndexDocument.CURRENT_SCHEMA_VERSION, next.ProjectStateId, next.Project, next.Revision,
            next.LastIssueId, next.LastReviewId, next.Issues.Select(item => item.Id).ToArray(),
            next.Reviews.Select(item => item.Id).ToArray());
        var indexPath = ProjectStoragePaths.IssueIndexFile(checkout);
        await ProjectStoragePaths.WriteAtomicAsync(indexPath, (stream, token) =>
            JsonSerializer.SerializeAsync(stream, index, ManagedProjectJsonContext.Default.IssueIndexDocument, token),
            true, cancellationToken).ConfigureAwait(false);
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

    private sealed class IssueUnitOfWork(FileStream claim, ManagedProjectData data, string checkout, TimeSpan retryDelay)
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
            var commitLock = await AcquireExclusiveLockAsync(ProjectStoragePaths.CommitLockFile(directory), retryDelay, cancellationToken)
                .ConfigureAwait(false);
            await using (commitLock.ConfigureAwait(false))
            {
                var current = await ReadShardedCoreAsync(checkout, Data.ProjectStateId, Data.Project, cancellationToken)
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
                await WriteShardedAsync(checkout, current, replacement, cancellationToken).ConfigureAwait(false);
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