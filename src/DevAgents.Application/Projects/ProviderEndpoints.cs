// -----------------------------------------------------------------------
// <copyright file="ProviderEndpoints.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Projects;

public static class ProviderEndpoints
{
    public static Uri GitHubApiBaseUri { get; } = new("https://api.github.com/");

    public static Uri DefaultGitLabApiBaseUri { get; } = new("https://gitlab.com/api/v4/");

    public static Uri RepositoryFetchUri(RepositoryIdentity identity, string fullName)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentException.ThrowIfNullOrWhiteSpace(fullName);
        var segments = fullName.Split('/');
        if (segments.Length < 2 || segments.Any(segment => string.IsNullOrWhiteSpace(segment) || segment is "." or ".."))
        {
            throw new InvalidOperationException("The provider returned an invalid repository path.");
        }

        var root = identity.Provider == RepositoryPlatform.GitHub
            ? new Uri("https://github.com/") : new Uri(identity.ApiBaseUri, "../../");
        return new(root, string.Join('/', segments.Select(Uri.EscapeDataString)) + ".git");
    }

    public static Uri NormalizeApiBaseUri(RepositoryPlatform provider, string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return provider switch
            {
                RepositoryPlatform.GitHub => GitHubApiBaseUri,
                RepositoryPlatform.GitLab => DefaultGitLabApiBaseUri,
                _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Unsupported repository provider."),
            };
        }

        if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out var parsed))
        {
            throw new ArgumentException("Enter an absolute repository server URL.", nameof(address));
        }

        return NormalizeApiBaseUri(provider, parsed);
    }

    public static Uri NormalizeApiBaseUri(RepositoryPlatform provider, Uri? address)
    {
        if (address is null)
        {
            return NormalizeApiBaseUri(provider, (string?)null);
        }

        if (!TryNormalizeApiBaseUri(provider, address, out var normalized, out var error))
        {
            throw error is null
                ? new ArgumentOutOfRangeException(nameof(provider), provider, "Unsupported repository provider.")
                : new ArgumentException(error, nameof(address));
        }

        return normalized!;
    }

    public static bool IsValidApiBaseUri(RepositoryPlatform provider, Uri? address)
    {
        return address is not null
            && TryNormalizeApiBaseUri(provider, address, out var normalized, out _)
            && address == normalized;
    }

    public static bool MatchesRemoteHost(GitRemote remote, RepositoryPlatform provider, Uri apiBaseUri)
    {
        ArgumentNullException.ThrowIfNull(remote);
        ArgumentNullException.ThrowIfNull(apiBaseUri);

        if (provider == RepositoryPlatform.GitHub)
        {
            return remote.Platform == RepositoryPlatform.GitHub && apiBaseUri == GitHubApiBaseUri;
        }

        if (remote.Address is null)
        {
            return remote.Platform == RepositoryPlatform.GitLab && apiBaseUri == DefaultGitLabApiBaseUri;
        }

        if (remote.Platform == RepositoryPlatform.GitHub
            || !TryParseRemoteEndpoint(remote.Address, out var scheme, out var host, out var port)
            || !string.Equals(host, apiBaseUri.Host, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!IsHttpScheme(scheme))
        {
            return true;
        }

        if (port != apiBaseUri.Port || !string.Equals(scheme, apiBaseUri.Scheme, StringComparison.OrdinalIgnoreCase)
            || !Uri.TryCreate(remote.Address, UriKind.Absolute, out var remoteUri))
        {
            return false;
        }

        const string apiPath = "/api/v4/";
        var path = apiBaseUri.AbsolutePath;
        return path.EndsWith(apiPath, StringComparison.OrdinalIgnoreCase) && (path.Length == apiPath.Length
            || remoteUri.AbsolutePath.StartsWith(path[..^apiPath.Length] + "/", StringComparison.Ordinal));
    }

    public static string ResolveRemoteProjectPath(GitRemote remote, RepositoryPlatform provider, Uri apiBaseUri)
    {
        ArgumentNullException.ThrowIfNull(remote);
        ArgumentNullException.ThrowIfNull(apiBaseUri);

        if (provider != RepositoryPlatform.GitLab || remote.Address is null
            || !TryParseRemoteEndpoint(remote.Address, out var scheme, out _, out _)
            || !IsHttpScheme(scheme))
        {
            return remote.FullName;
        }

        var path = apiBaseUri.AbsolutePath.Trim('/');
        var subpath = path.EndsWith("/api/v4", StringComparison.OrdinalIgnoreCase)
            ? path[..^"/api/v4".Length]
            : "";
        if (string.IsNullOrEmpty(subpath))
        {
            return remote.FullName;
        }

        var prefix = subpath + "/";
        return remote.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? remote.FullName[prefix.Length..]
            : remote.FullName;
    }

    private static bool TryNormalizeApiBaseUri(RepositoryPlatform provider, Uri address, out Uri? normalized, out string? error)
    {
        normalized = null;
        if (!address.IsAbsoluteUri || string.IsNullOrEmpty(address.Host)
            || !string.IsNullOrEmpty(address.UserInfo)
            || !string.IsNullOrEmpty(address.Query)
            || !string.IsNullOrEmpty(address.Fragment))
        {
            error = "Enter a valid server URL without credentials, query parameters, or fragments.";
            return false;
        }

        if (provider == RepositoryPlatform.GitHub)
        {
            if (!string.Equals(address.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(address.Host, GitHubApiBaseUri.Host, StringComparison.OrdinalIgnoreCase)
                || !address.IsDefaultPort
                || address.AbsolutePath.Trim('/') is not "")
            {
                error = "GitHub connections must use https://api.github.com/.";
                return false;
            }

            normalized = GitHubApiBaseUri;
            error = null;
            return true;
        }

        if (provider != RepositoryPlatform.GitLab)
        {
            error = null;
            return false;
        }

        if (!IsHttpScheme(address.Scheme))
        {
            error = "GitLab connections must use an https:// or http:// server URL.";
            return false;
        }

        var segments = address.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(segment => segment is "." or "..")
            || address.OriginalString.Split(['/', '\\',], StringSplitOptions.RemoveEmptyEntries)
                .Any(segment => segment is "." or ".."))
        {
            error = "Enter a valid GitLab server URL path.";
            return false;
        }

        var prefixSegments = segments.Length >= 2
            && string.Equals(segments[^2], "api", StringComparison.OrdinalIgnoreCase)
            && string.Equals(segments[^1], "v4", StringComparison.OrdinalIgnoreCase)
            ? segments[..^2]
            : segments;
        var apiPath = prefixSegments.Length == 0
            ? "/api/v4/"
            : "/" + string.Join('/', prefixSegments) + "/api/v4/";
        var scheme = string.Equals(address.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            ? Uri.UriSchemeHttps : Uri.UriSchemeHttp;
        normalized = new UriBuilder(scheme, address.Host, address.IsDefaultPort ? -1 : address.Port, apiPath).Uri;
        error = null;
        return true;
    }

    private static bool IsHttpScheme(string scheme)
    {
        return string.Equals(scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || string.Equals(scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryParseRemoteEndpoint(string address, out string scheme, out string host, out int port)
    {
        var trimmed = address.Trim();
        if (trimmed.StartsWith("git@", StringComparison.OrdinalIgnoreCase))
        {
            var colon = trimmed.IndexOf(':', StringComparison.Ordinal);
            if (colon > 4)
            {
                scheme = "ssh";
                host = trimmed[4..colon];
                port = 22;
                return !string.IsNullOrEmpty(host);
            }
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
        {
            scheme = uri.Scheme;
            host = uri.Host;
            port = uri.Port;
            return true;
        }

        scheme = "";
        host = "";
        port = 0;
        return false;
    }
}