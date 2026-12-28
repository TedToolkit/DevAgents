// -----------------------------------------------------------------------
// <copyright file="ProviderHttp.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net;

using Octokit;
using Octokit.Internal;

namespace DevAgents.Infrastructure;

internal static class ProviderHttp
{
    public static HttpClientAdapter CreateGitHubAdapter(in TimeSpan timeout)
    {
        var adapter = new HttpClientAdapter(CreateHandler);
        adapter.SetRequestTimeout(timeout);
        return adapter;
    }

    public static GitHubClient CreateGitHubClient(Uri apiBaseUri, string token, HttpClientAdapter adapter)
    {
        var connection = new Connection(
            new ProductHeaderValue("DevAgents"),
            apiBaseUri,
            new InMemoryCredentialStore(new Credentials(token)),
            adapter,
            new SimpleJsonSerializer());
        return new(connection);
    }

    public static SocketsHttpHandler CreateHandler()
    {
        return new()
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            AutomaticDecompression = DecompressionMethods.All,
        };
    }
}