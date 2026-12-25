// -----------------------------------------------------------------------
// <copyright file="ITaskWorktreeManager.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

public interface ITaskWorktreeManager
{
    Task<TaskWorktreeHandle> EnsureWorktreeAsync(
        string checkout, int taskId, string targetBranch, string targetRevision, bool readOnly,
        CancellationToken cancellationToken);

    Task<TaskWipSnapshot> ExportWipPatchAndResetAsync(
        string worktreePath, string patchPath, CancellationToken cancellationToken);

    Task<TaskCheckpointCommitResult> CommitCheckpointAsync(
        string worktreePath, string message, IReadOnlyList<string>? allowedPaths, bool documentationOnly,
        CancellationToken cancellationToken);

    Task<string> GetDiffStatAsync(
        string worktreePath, string baseCommitSha, CancellationToken cancellationToken);

    Task RemoveWorktreeAsync(
        string checkout, int taskId, CancellationToken cancellationToken);
}