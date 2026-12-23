// -----------------------------------------------------------------------
// <copyright file="RepositoryIdentity.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record RepositoryIdentity(RepositoryPlatform Provider, Uri ApiBaseUri, long RepositoryId)
{
    public static string ServerLabel(RepositoryPlatform provider, Uri api)
    {
        ArgumentNullException.ThrowIfNull(api);
        if (provider == RepositoryPlatform.GitHub && api.Host == "api.github.com")
        {
            return "github.com";
        }

        var prefix = api.AbsolutePath.TrimEnd('/');
        if (provider == RepositoryPlatform.GitLab && prefix.EndsWith("/api/v4", StringComparison.OrdinalIgnoreCase))
        {
            prefix = prefix[..^"/api/v4".Length];
        }

        return api.Authority + prefix;
    }
}