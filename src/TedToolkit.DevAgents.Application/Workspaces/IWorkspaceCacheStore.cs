// -----------------------------------------------------------------------
// <copyright file="IWorkspaceCacheStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Workspaces;

public interface IWorkspaceCacheStore
{
    Task<WorkspaceObservationCache?> ReadAsync(Guid workspaceId, CancellationToken cancellationToken);

    Task WriteAsync(WorkspaceObservationCache cache, CancellationToken cancellationToken);
}