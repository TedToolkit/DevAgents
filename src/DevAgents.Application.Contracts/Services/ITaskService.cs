// -----------------------------------------------------------------------
// <copyright file="ITaskService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Contracts.Services;

public interface ITaskService
{
    bool IsPreview
    {
        get
        {
            return false;
        }
    }

    Task<TaskProjectView> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken);

    Task<TaskPreparation> PrepareAsync(RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection,
        bool queue, CancellationToken cancellationToken);

    Task<TaskPreparation> PrepareInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project,
        IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken);

    async Task<IReadOnlyList<TaskPreparation>> PrepareGroupedAsync(RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection,
        bool queue, CancellationToken cancellationToken)
    {
        return [await PrepareAsync(project, selection, queue, cancellationToken).ConfigureAwait(false),];
    }

    async Task<IReadOnlyList<TaskPreparation>> PrepareGroupedInWorkspaceAsync(string root, Guid projectStateId,
        RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken)
    {
        return [await PrepareInWorkspaceAsync(root, projectStateId, project, selection, queue, cancellationToken).ConfigureAwait(false),];
    }

#pragma warning disable RCS1231 // The asynchronous implementations require a by-value cancellation token.
    Task EditDefinitionAsync(string root, Guid projectStateId, RepositoryIdentity project, int id, int expectedRevision,
        TaskDefinitionEdit edit,
        CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken)
            : Task.FromException(new NotSupportedException("Editing Task definitions is unavailable."));
    }

#pragma warning restore RCS1231

    Task QueueAsync(RepositoryIdentity project, int id, CancellationToken cancellationToken);

    Task ControlAsync(RepositoryIdentity project, int id, TaskControlAction action, CancellationToken cancellationToken);

    Task ControlInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
        TaskControlAction action, CancellationToken cancellationToken);

#pragma warning disable RCS1231 // The asynchronous implementations require a by-value cancellation token.
    Task ReconcileAfterRestartAsync(RepositoryIdentity project, CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;
    }
#pragma warning restore RCS1231
}