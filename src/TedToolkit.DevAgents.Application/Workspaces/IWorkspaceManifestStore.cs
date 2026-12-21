// -----------------------------------------------------------------------
// <copyright file="IWorkspaceManifestStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Workspaces;

public interface IWorkspaceManifestStore
{
    Task<WorkspaceDocument> OpenAsync(string root, CancellationToken cancellationToken);

    Task<IAsyncDisposable> ClaimAsync(string root, CancellationToken cancellationToken);

    Task<WorkspaceDocument?> ReadAsync(string root, CancellationToken cancellationToken);

    Task<WorkspaceDocument> WriteAsync(string root, WorkspaceManifest manifest, string? expectedRevision,
        CancellationToken cancellationToken);
}