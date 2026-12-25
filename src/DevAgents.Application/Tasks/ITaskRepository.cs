// -----------------------------------------------------------------------
// <copyright file="ITaskRepository.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

public interface ITaskRepository
{
    Task<TaskProjectData> ReadAsync(Guid projectStateId, RepositoryIdentity project, string checkout, CancellationToken cancellationToken);

    Task<PreparedTask?> FindTaskAsync(Guid projectStateId, RepositoryIdentity project, string checkout, int taskId,
        CancellationToken cancellationToken);

    Task<TaskPreparation?> FindPreparationAsync(Guid projectStateId, RepositoryIdentity project, string checkout, Guid preparationId,
        CancellationToken cancellationToken);

    Task<TaskProjectView> ReadPreviewAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken);

    Task<TResult> UpdatePreviewAsync<TResult>(Guid projectStateId, RepositoryIdentity project, string checkout,
        Func<TaskProjectView, (TaskProjectView View, TResult Result)> update, CancellationToken cancellationToken);

    Task<ITaskUnitOfWork> BeginUnitOfWorkAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken);
}