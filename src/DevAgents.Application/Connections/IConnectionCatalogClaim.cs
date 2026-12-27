// -----------------------------------------------------------------------
// <copyright file="IConnectionCatalogClaim.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Connections;

public interface IConnectionCatalogClaim : IAsyncDisposable
{
    ConnectionCatalog Catalog { get; }

    Task WriteAsync(ConnectionCatalog catalog, CancellationToken cancellationToken);
}