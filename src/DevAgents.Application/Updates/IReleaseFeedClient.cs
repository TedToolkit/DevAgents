// -----------------------------------------------------------------------
// <copyright file="IReleaseFeedClient.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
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