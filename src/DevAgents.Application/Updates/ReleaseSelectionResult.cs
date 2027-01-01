// -----------------------------------------------------------------------
// <copyright file="ReleaseSelectionResult.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Updates;

public sealed record ReleaseSelectionResult(
    bool IsNewer,
    AvailableReleaseInfo? Release,
    IReadOnlyList<GitHubReleaseAssetRecord> Assets,
    string Summary)
{
    public static ReleaseSelectionResult Newer(
        AvailableReleaseInfo release,
        IReadOnlyList<GitHubReleaseAssetRecord> assets,
        string summary)
    {
        return new(true, release, assets, summary);
    }

    public static ReleaseSelectionResult Current(string summary)
    {
        return new(false, null, [], summary);
    }
}