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
    Task<TaskProjectView> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken);

    Task<TaskPreparation> PrepareAsync(RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection,
        bool queue, CancellationToken cancellationToken);

    Task<TaskPreparation> PrepareInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project,
        IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken);

    Task QueueAsync(RepositoryIdentity project, int id, CancellationToken cancellationToken);

    Task ControlAsync(RepositoryIdentity project, int id, TaskControlAction action, CancellationToken cancellationToken);

    Task ControlInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
        TaskControlAction action, CancellationToken cancellationToken);
}