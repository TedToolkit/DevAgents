// -----------------------------------------------------------------------
// <copyright file="IWorkspaceCacheStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Workspaces;

public interface IWorkspaceCacheStore
{
    Task<CachedProjectObservation?> ReadStartupPreviewAsync(string checkout, ProjectRegistration project, Guid credentialId,
        CancellationToken cancellationToken);

    Task<CachedProjectObservation?> ReadAsync(string checkout, ProjectRegistration project, Guid credentialId,
        CancellationToken cancellationToken);

    Task WriteAsync(string checkout, ProjectRegistration project, Guid credentialId, CachedProjectObservation observation,
        CancellationToken cancellationToken);
}