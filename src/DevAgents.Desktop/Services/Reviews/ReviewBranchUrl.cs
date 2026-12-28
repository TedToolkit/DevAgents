// -----------------------------------------------------------------------
// <copyright file="ReviewBranchUrl.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal static class ReviewBranchUrl
{
    internal static Uri? Build(NativePullRequest? pullRequest, ProjectObservation? project, bool isSourceBranch)
    {
        if (pullRequest is null)
        {
            return null;
        }

        var branchName = isSourceBranch ? pullRequest.SourceBranch : pullRequest.TargetBranch;
        if (string.IsNullOrWhiteSpace(branchName))
        {
            return null;
        }

        var platform = ResolvePlatform(pullRequest.Url, project);
        var repositoryBase = ResolveRepositoryBase(pullRequest, isSourceBranch);
        if (repositoryBase is null)
        {
            return null;
        }

        var encodedBranch = string.Join('/', branchName.Split('/').Select(Uri.EscapeDataString));
        var treeSegment = platform == RepositoryPlatform.GitLab ? "/-/tree/" : "/tree/";
        var candidate = repositoryBase.AbsoluteUri.TrimEnd('/') + treeSegment + encodedBranch;
        return Uri.TryCreate(candidate, UriKind.Absolute, out var result) ? result : null;
    }

    private static RepositoryPlatform ResolvePlatform(Uri reviewUrl, ProjectObservation? project)
    {
        if (project is not null)
        {
            return project.Registration.Identity.Provider;
        }

        var path = reviewUrl.AbsolutePath;
        if (path.Contains("/-/merge_requests/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/merge_requests/", StringComparison.OrdinalIgnoreCase))
        {
            return RepositoryPlatform.GitLab;
        }

        return RepositoryPlatform.GitHub;
    }

    private static Uri? ResolveRepositoryBase(NativePullRequest pullRequest, bool isSourceBranch)
    {
        if (isSourceBranch && pullRequest.SourceRepositoryUrl is { } sourceRepositoryUrl)
        {
            return sourceRepositoryUrl;
        }

        var url = pullRequest.Url;
        var path = url.AbsolutePath;
        var markerIndex = IndexOfAny(path, ["/-/merge_requests/", "/merge_requests/", "/pull/",]);
        if (markerIndex <= 0)
        {
            return null;
        }

        var repoPath = path[..markerIndex].TrimEnd('/');
        if (string.IsNullOrEmpty(repoPath))
        {
            return null;
        }

        var builder = new UriBuilder(url) { Path = repoPath, Query = "", Fragment = "", };
        return builder.Uri;
    }

    private static int IndexOfAny(string text, IReadOnlyList<string> markers)
    {
        var best = -1;
        foreach (var marker in markers)
        {
            var index = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index >= 0 && (best < 0 || index < best))
            {
                best = index;
            }
        }

        return best;
    }
}