// -----------------------------------------------------------------------
// <copyright file="IConnectionCatalogClaim.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Connections;

public interface IConnectionCatalogClaim : IAsyncDisposable
{
    ConnectionCatalog Catalog { get; }

    Task WriteAsync(ConnectionCatalog catalog, CancellationToken cancellationToken);
}