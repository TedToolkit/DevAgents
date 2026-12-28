// -----------------------------------------------------------------------
// <copyright file="GitLabDiscussionPositionPayload.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Infrastructure.Reviews;

internal sealed record GitLabDiscussionPositionPayload(
    [property: JsonPropertyName("position_type")]
    string PositionType,
    [property: JsonPropertyName("base_sha")]
    string BaseSha,
    [property: JsonPropertyName("start_sha")]
    string StartSha,
    [property: JsonPropertyName("head_sha")]
    string HeadSha,
    [property: JsonPropertyName("new_path")]
    string NewPath,
    [property: JsonPropertyName("old_path")]
    string OldPath,
    [property: JsonPropertyName("new_line")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? NewLine,
    [property: JsonPropertyName("old_line")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? OldLine);