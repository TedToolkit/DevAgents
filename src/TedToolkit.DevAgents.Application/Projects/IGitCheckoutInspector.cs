// -----------------------------------------------------------------------
// <copyright file="IGitCheckoutInspector.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Projects;

public interface IGitCheckoutInspector
{
    Task<string> ResolveWorkspaceRootAsync(string root, CancellationToken cancellationToken);

    Task<IReadOnlyList<GitCheckout>> DiscoverAsync(string root, CancellationToken cancellationToken);

    Task<GitCheckout> InspectAsync(string root, string checkout, CancellationToken cancellationToken);

    Task<GitCheckout> ConfigureRemoteAsync(string root, string checkout, RepositoryPlatform provider, string address,
        CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<string, string>> ReadGuidanceAsync(string checkout, string branch, string revision,
        CancellationToken cancellationToken);

    Task<GuidanceObservation> InspectGuidanceAsync(string checkout, string branch, string revision, CancellationToken cancellationToken);
}