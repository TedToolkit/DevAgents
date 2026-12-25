// -----------------------------------------------------------------------
// <copyright file="IManagedProjectStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Issues;

public interface IManagedProjectStore
{
    Task<ManagedProjectData> ReadAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken);

    Task<IManagedProjectClaim> ClaimAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken);

    bool AreEquivalent(ManagedProjectData left, ManagedProjectData right);
}