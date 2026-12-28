// -----------------------------------------------------------------------
// <copyright file="GitHubCreateReviewCommentPayload.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Infrastructure.Reviews;

internal sealed record GitHubCreateReviewCommentPayload(
    string Path,
    int Line,
    string Side,
    [property: JsonPropertyName("start_line")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? StartLine,
    [property: JsonPropertyName("start_side")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? StartSide,
    string Body);