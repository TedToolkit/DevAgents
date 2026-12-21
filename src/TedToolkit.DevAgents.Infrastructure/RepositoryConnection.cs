// -----------------------------------------------------------------------
// <copyright file="RepositoryConnection.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Infrastructure;

internal static class RepositoryConnection
{
    public static string? ReadCredential(RepositoryReference repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var baseUri = repository.ApiBaseUri;
        if (!baseUri.IsAbsoluteUri || baseUri.Scheme is not ("http" or "https")
            || baseUri.UserInfo.Length > 0 || baseUri.Query.Length > 0 || baseUri.Fragment.Length > 0)
        {
            throw new ArgumentException("The API base URL must be an HTTP or HTTPS address without credentials, a query, or a fragment.");
        }

        if (string.IsNullOrWhiteSpace(repository.CredentialVariable))
        {
            return null;
        }

        var credential = Environment.GetEnvironmentVariable(repository.CredentialVariable);
        return !string.IsNullOrWhiteSpace(credential)
            ? credential : throw new InvalidOperationException("The configured credential environment variable is empty or unavailable.");
    }

    public static string[] ParseProjectPath(string project, int minimumSegments, int? maximumSegments = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        var segments = project.Trim().Split('/');
        if (segments.Length < minimumSegments || (maximumSegments.HasValue && segments.Length > maximumSegments.Value)
            || segments.Any(segment => string.IsNullOrWhiteSpace(segment) || segment is "." or ".."))
        {
            throw new ArgumentException("Enter a complete repository path, such as owner/project or group/subgroup/project.");
        }

        return segments;
    }
}