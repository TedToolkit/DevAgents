// -----------------------------------------------------------------------
// <copyright file="IRepositoryProvider.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Repositories;

public interface IRepositoryProvider
{
    RepositoryPlatform Platform { get; }

    Task<RepositorySnapshot> InspectAsync(RepositoryReference repository, CancellationToken cancellationToken);

    Task<IReadOnlyList<RepositoryIssue>> ListIssuesAsync(RepositoryReference repository, CancellationToken cancellationToken);
}