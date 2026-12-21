// -----------------------------------------------------------------------
// <copyright file="IRepositoryProvider.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Repositories;

public interface IRepositoryProvider
{
    RepositoryPlatform Platform { get; }

    Task<RepositorySnapshot> InspectAsync(RepositoryReference repository, CancellationToken cancellationToken);

    Task<IReadOnlyList<RepositoryIssue>> ListIssuesAsync(RepositoryReference repository, CancellationToken cancellationToken);

    Task<RepositoryIssue> CreateIssueAsync(
        RepositoryReference repository, string title, string body, CancellationToken cancellationToken);
}