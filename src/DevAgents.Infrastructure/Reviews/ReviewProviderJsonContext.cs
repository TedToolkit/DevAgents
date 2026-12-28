// -----------------------------------------------------------------------
// <copyright file="ReviewProviderJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Infrastructure.Reviews;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(GitHubCreateReviewPayload))]
[JsonSerializable(typeof(GitHubCreateReviewCommentPayload))]
[JsonSerializable(typeof(GitHubGraphQlRequest))]
[JsonSerializable(typeof(GitLabCreateDiscussionPayload))]
[JsonSerializable(typeof(GitLabDiscussionPositionPayload))]
[JsonSerializable(typeof(GitLabCreateNotePayload))]
[JsonSerializable(typeof(GitLabResolveDiscussionPayload))]
internal sealed partial class ReviewProviderJsonContext : JsonSerializerContext;