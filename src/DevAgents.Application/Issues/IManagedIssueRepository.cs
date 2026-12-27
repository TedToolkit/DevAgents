// -----------------------------------------------------------------------
// <copyright file="IManagedIssueRepository.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Issues;

public interface IManagedIssueRepository
{
    Task<ManagedProjectData> ReadAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken);

    Task<ManagedIssue?> FindIssueAsync(Guid projectStateId, RepositoryIdentity project, string checkout, int issueId,
        CancellationToken cancellationToken);

    Task<IManagedIssueUnitOfWork> BeginUnitOfWorkAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken);

    bool AreEquivalent(ManagedProjectData left, ManagedProjectData right);
}