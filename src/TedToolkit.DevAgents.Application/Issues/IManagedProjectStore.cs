// -----------------------------------------------------------------------
// <copyright file="IManagedProjectStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Issues;

public interface IManagedProjectStore
{
    Task<IManagedProjectClaim> ClaimAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken);
}