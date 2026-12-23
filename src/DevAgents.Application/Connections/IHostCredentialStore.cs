// -----------------------------------------------------------------------
// <copyright file="IHostCredentialStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Connections;

public interface IHostCredentialStore
{
    Task<IAsyncDisposable> ClaimAsync(Guid id, CancellationToken cancellationToken);

    Task<HostCredential?> ReadAsync(Guid id, CancellationToken cancellationToken);

    Task<HostCredential?> ReadLegacyGitHubAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> SaveAsync(Guid id, string token, bool allowSessionOnly, CancellationToken cancellationToken);

    Task<bool> SaveAsync(Guid id, HostCredential credential, bool allowSessionOnly, CancellationToken cancellationToken);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken);
}