// -----------------------------------------------------------------------
// <copyright file="ReleaseSelectionResult.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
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