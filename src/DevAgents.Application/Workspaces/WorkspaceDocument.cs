// -----------------------------------------------------------------------
// <copyright file="WorkspaceDocument.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Workspaces;

public sealed record WorkspaceDocument(WorkspaceManifest Manifest, string Revision)
{
    public IReadOnlyList<GitCheckout> Checkouts { get; init; } = [];

    public IReadOnlyList<ProviderConnection> LegacyConnections { get; init; } = [];
}