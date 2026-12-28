// -----------------------------------------------------------------------
// <copyright file="IReviewWorktreeManager.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Reviews;

public interface IReviewWorktreeManager
{
    Task<ReviewWorktreeHandle> EnsureReadOnlyWorktreeAsync(
        string checkout,
        RepositoryPlatform platform,
        int pullRequestNumber,
        string? sourceBranch,
        string? headSha,
        string? baseSha,
        string? token,
        CancellationToken cancellationToken);

    Task RemoveWorktreeAsync(
        string checkout,
        int pullRequestNumber,
        CancellationToken cancellationToken);
}