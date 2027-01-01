// -----------------------------------------------------------------------
// <copyright file="GitHubCreateReviewPayload.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Infrastructure.Reviews;

internal sealed record GitHubCreateReviewPayload(
    [property: JsonPropertyName("commit_id")]
    string CommitId,
    string Body,
    string Event,
    IReadOnlyList<GitHubCreateReviewCommentPayload> Comments);