// -----------------------------------------------------------------------
// <copyright file="CachedProjectObservation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Workspaces;

public sealed record CachedProjectObservation(RepositoryIdentity Identity, GuidanceObservation? Guidance,
    IssueObservation Issues, string? Diagnostic, Guid? CredentialId = null)
{
    public ProjectPresentation? Presentation { get; init; }

    public ProjectSetupObservation? Setup { get; init; }
}