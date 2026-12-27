// -----------------------------------------------------------------------
// <copyright file="IConnectionCatalogStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Connections;

public interface IConnectionCatalogStore
{
    Task<ConnectionCatalog> ReadAsync(CancellationToken cancellationToken);

    Task<IConnectionCatalogClaim> ClaimAsync(CancellationToken cancellationToken);
}