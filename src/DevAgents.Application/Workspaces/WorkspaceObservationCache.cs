// -----------------------------------------------------------------------
// <copyright file="WorkspaceObservationCache.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Workspaces;

public sealed record WorkspaceObservationCache(int SchemaVersion, Guid WorkspaceId,
    IReadOnlyList<CachedProjectObservation> Projects);