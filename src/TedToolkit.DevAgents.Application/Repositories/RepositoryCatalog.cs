// -----------------------------------------------------------------------
// <copyright file="RepositoryCatalog.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DependencyInjection;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Contracts.Services;

namespace TedToolkit.DevAgents.Application.Repositories;

[Singleton]
public sealed class RepositoryCatalog(IEnumerable<IRepositoryProvider> providers) : IRepositoryService
{
    private readonly Dictionary<RepositoryPlatform, IRepositoryProvider> _providers =
        providers.ToDictionary(provider => provider.Platform);

    public string DefaultApiAddress(RepositoryPlatform platform)
    {
        return platform switch
        {
            RepositoryPlatform.GitHub => "https://api.github.com/",
            RepositoryPlatform.GitLab => "https://gitlab.com/api/v4/",
            _ => throw new ArgumentOutOfRangeException(nameof(platform)),
        };
    }

    public Task<RepositorySnapshot> InspectAsync(
        RepositoryPlatform platform,
        string apiAddress,
        string project,
        string credentialVariable,
        CancellationToken cancellationToken)
    {
        return InspectAsync(
            new RepositoryReference(platform, new Uri(apiAddress, UriKind.Absolute), project, credentialVariable), cancellationToken);
    }

    public Task<RepositorySnapshot> InspectAsync(RepositoryReference repository, in CancellationToken cancellationToken)
    {
        return GetProvider(repository).InspectAsync(repository, cancellationToken);
    }

    public IRepositoryProvider GetProvider(RepositoryReference repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        return _providers[repository.Platform];
    }

    [Singleton<IRepositoryService>]
    internal static IRepositoryService AsContract(RepositoryCatalog service)
    {
        return service;
    }
}