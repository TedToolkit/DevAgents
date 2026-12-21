// -----------------------------------------------------------------------
// <copyright file="WorkspaceObservationCache.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Workspaces;

public sealed record WorkspaceObservationCache(int SchemaVersion, Guid WorkspaceId,
    IReadOnlyList<CachedProjectObservation> Projects);