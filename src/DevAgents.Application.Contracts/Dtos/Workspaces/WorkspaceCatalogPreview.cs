// -----------------------------------------------------------------------
// <copyright file="WorkspaceCatalogPreview.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record WorkspaceCatalogPreview(IReadOnlyList<GitCheckout> Checkouts,
    IReadOnlyList<WorkspaceProjectPreview> Projects)
{
    public DateTimeOffset? NextSynchronizationAt { get; init; }
}