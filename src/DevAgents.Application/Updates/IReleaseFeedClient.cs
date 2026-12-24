// -----------------------------------------------------------------------
// <copyright file="IReleaseFeedClient.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Updates;

public interface IReleaseFeedClient
{
    Task<ReleaseFeedResponse> ListReleasesAsync(Uri listingUri, CancellationToken cancellationToken);

    Task<string> ReadAssetTextAsync(GitHubReleaseAssetRecord asset, CancellationToken cancellationToken);

    Task<string> DownloadAssetAsync(
        GitHubReleaseAssetRecord asset,
        string destinationPath,
        Action<int>? progress,
        CancellationToken cancellationToken);
}