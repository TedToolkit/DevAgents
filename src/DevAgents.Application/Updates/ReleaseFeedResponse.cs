// -----------------------------------------------------------------------
// <copyright file="ReleaseFeedResponse.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Updates;

public sealed record ReleaseFeedResponse(
    bool Found,
    IReadOnlyList<GitHubReleaseRecord> Releases,
    string? FailureReason)
{
    public static ReleaseFeedResponse Success(IReadOnlyList<GitHubReleaseRecord> releases)
    {
        return new(true, releases, null);
    }

    public static ReleaseFeedResponse NotFound()
    {
        return new(false, [], null);
    }

    public static ReleaseFeedResponse Failed(string reason)
    {
        return new(false, [], reason);
    }
}