// -----------------------------------------------------------------------
// <copyright file="IReviewRoundRepository.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Reviews;

public interface IReviewRoundRepository
{
    Task<ReviewWorkspaceState?> ReadAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int nativePullRequestNumber,
        CancellationToken cancellationToken);

    Task SaveAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        ReviewWorkspaceState state,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ReviewWorkspaceState>> ListProjectStatesAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        CancellationToken cancellationToken);
}