// -----------------------------------------------------------------------
// <copyright file="IReviewProviderClient.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Reviews;

public interface IReviewProviderClient
{
    RepositoryPlatform Platform { get; }

    Task<ReviewSnapshot> FetchSnapshotAsync(
        RepositoryIdentity project,
        int pullRequestNumber,
        string token,
        NativeAccount? currentUser,
        CancellationToken cancellationToken);

    Task<string?> GetCurrentHeadShaAsync(
        RepositoryIdentity project,
        int pullRequestNumber,
        string token,
        CancellationToken cancellationToken);

    Task<ReviewProviderPublishResult> PublishReviewAsync(
        RepositoryIdentity project,
        int pullRequestNumber,
        ReviewProviderPublishPayload payload,
        string token,
        CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<string, string?>> ResolveThreadsAsync(
        RepositoryIdentity project,
        int pullRequestNumber,
        IReadOnlyList<string> threadIds,
        string token,
        CancellationToken cancellationToken);
}