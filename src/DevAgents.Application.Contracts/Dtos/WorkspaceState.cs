// -----------------------------------------------------------------------
// <copyright file="WorkspaceState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record WorkspaceState(string? Root, WorkspaceManifest? Manifest, IReadOnlyList<ConnectionObservation> Connections,
    IReadOnlyList<ProjectObservation> Projects, IReadOnlyList<GitCheckout> DiscoveredCheckouts)
{
    public bool IsDiscovering { get; init; }

    public bool IsInitializing { get; init; }
}