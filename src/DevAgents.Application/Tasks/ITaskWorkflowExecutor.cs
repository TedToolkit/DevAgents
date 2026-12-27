// -----------------------------------------------------------------------
// <copyright file="ITaskWorkflowExecutor.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

public interface ITaskWorkflowExecutor
{
    event EventHandler<TaskWorkflowChangedEventArgs>? WorkflowChanged;

    void NotifyWorkflowChanged(
        in Guid projectStateId, RepositoryIdentity project, int taskId, string? stageTitle = null, string? message = null,
        TaskWorkflowChangeKind kind = TaskWorkflowChangeKind.StateChanged);

    bool IsRunning(in Guid projectStateId, int taskId);

#pragma warning disable RCS1231 // Async method cannot take an in parameter.
    Task StartOrResumeAsync(
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        int taskId,
        TaskValidationHandler validateTask,
        CancellationToken cancellationToken);

    Task ReconcileOrphanedRunsAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        CancellationToken cancellationToken);

    Task PauseAsync(Guid projectStateId, int taskId, CancellationToken cancellationToken);

    Task CancelAsync(
        Guid projectStateId, string checkout, int taskId, string? branchName, CancellationToken cancellationToken);

    Task WaitForIdleAsync(Guid projectStateId, int taskId, CancellationToken cancellationToken);
#pragma warning restore RCS1231
}