// -----------------------------------------------------------------------
// <copyright file="ITaskWorktreeManager.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

public interface ITaskWorktreeManager
{
    Task<TaskWorktreeHandle> EnsureWorktreeAsync(
        string checkout, int taskId, string branchName, string targetBranch, string targetRevision, bool readOnly,
        CancellationToken cancellationToken, TaskDeliveryRecord? delivery = null);

    Task<string> CreateInitialCommitIfNeededAsync(
        string worktreePath, string baseCommitSha, string message, CancellationToken cancellationToken);

    Task PushBranchAsync(
        string worktreePath, string branchName, string candidateSha, string? token, RepositoryPlatform platform,
        CancellationToken cancellationToken, bool forceWithLease = false);

    Task<string> FetchTargetBranchHeadAsync(
        string checkout, string targetBranch, string? token, RepositoryPlatform platform,
        CancellationToken cancellationToken);

    Task<TaskCandidateFinalizeResult> FinalizeCandidateAsync(
        string worktreePath, string baseCommitSha, string commitMessage,
        CancellationToken cancellationToken, TaskGitCommitIdentity? identity = null);

    Task<TaskBranchRebaseResult> TryRebaseOntoTargetAsync(
        string worktreePath, string oldBaseCommitSha, string targetCommitSha,
        CancellationToken cancellationToken);

    Task<TaskConflictWorkspaceResult> PrepareConflictResolutionWorktreeAsync(
        string worktreePath, string oldBaseCommitSha, string candidateCommitSha, string targetCommitSha,
        CancellationToken cancellationToken);

    Task<string> PushDirectToTargetBranchAsync(
        string worktreePath, string checkout, string targetBranch, string candidateSha, string? token, RepositoryPlatform platform,
        CancellationToken cancellationToken);

    Task DeleteLocalBranchAsync(
        string checkout, string branchName, string? protectedBranch, CancellationToken cancellationToken);

    Task DeleteRemoteBranchAsync(
        string checkout, string branchName, string? protectedBranch, string? token, RepositoryPlatform platform,
        CancellationToken cancellationToken);

    Task<TaskWipSnapshot> ExportWipPatchAndResetAsync(
        string worktreePath, string patchPath, CancellationToken cancellationToken);

    Task<TaskCheckpointCommitResult> CommitCheckpointAsync(
        string worktreePath, string message, IReadOnlyList<string>? allowedPaths, bool documentationOnly,
        CancellationToken cancellationToken, TaskGitCommitIdentity? identity = null);

    Task<string> GetDiffStatAsync(
        string worktreePath, string baseCommitSha, CancellationToken cancellationToken);

    Task<string> GetDiffAsync(
        string worktreePath, string baseCommitSha, int maxChars, CancellationToken cancellationToken);

    Task<string?> RemoveWorktreeAsync(
        string checkout, int taskId, string? branchName, CancellationToken cancellationToken);

    Task<string> ReadCleanTreeAsync(string worktreePath, string candidateSha, CancellationToken cancellationToken);

    Task<string> ResolveHeadShaAsync(
        string worktreePath, string fallback, CancellationToken cancellationToken);
}