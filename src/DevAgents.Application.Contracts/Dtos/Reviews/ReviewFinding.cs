// -----------------------------------------------------------------------
// <copyright file="ReviewFinding.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ReviewFinding(
    string Id,
    ReviewFindingSeverity Severity,
    string FilePath,
    ReviewDiffSide Side,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? StartLine,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? EndLine,
    string Title,
    string Body,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SuggestedFix,
    string Fingerprint,
    bool IsSelected,
    bool IsDismissed = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EditedBody = null,
    bool PublishedAsGeneralFallback = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PublishedCommentId = null,
    ReviewFindingCategory Category = ReviewFindingCategory.CodeDefect)
{
    [JsonIgnore]
    public string EffectiveBody
    {
        get
        {
            return string.IsNullOrWhiteSpace(EditedBody) ? Body : EditedBody;
        }
    }
}