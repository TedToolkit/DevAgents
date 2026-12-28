// -----------------------------------------------------------------------
// <copyright file="ReviewProviderPublishResult.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Reviews;

public sealed record ReviewProviderPublishResult(
    string? NativeReviewId,
    IReadOnlyDictionary<string, string?> PublishedCommentIdsByFindingId,
    IReadOnlyList<string> FallbackFindingIds);