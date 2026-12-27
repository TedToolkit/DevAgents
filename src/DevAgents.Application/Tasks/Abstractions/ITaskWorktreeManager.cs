// -----------------------------------------------------------------------
// <copyright file="ITaskWorktreeManager.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

public interface ITaskWorktreeManager
{
    Task<TaskWorktreeHandle> EnsureWorktreeAsync(
        string checkout, int taskId, string branchName, string targetBranch, string targetRevision, bool readOnly,
        CancellationToken cancellationToken);

    Task<string> CreateInitialCommitIfNeededAsync(
        string worktreePath, string baseCommitSha, string message, CancellationToken cancellationToken);

    Task PushBranchAsync(
        string worktreePath, string branchName, string? token, RepositoryPlatform platform,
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

    Task RemoveWorktreeAsync(
        string checkout, int taskId, string? branchName, CancellationToken cancellationToken);

    Task<string> ResolveHeadShaAsync(
        string worktreePath, string fallback, CancellationToken cancellationToken);
}