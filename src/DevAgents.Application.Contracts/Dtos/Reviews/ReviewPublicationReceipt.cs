// -----------------------------------------------------------------------
// <copyright file="ReviewPublicationReceipt.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ReviewPublicationReceipt(
    DateTimeOffset PublishedAt,
    string PublishedHeadSha,
    ReviewVerdict Verdict,
    string Summary,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NativeReviewId,
    int PublishedFindingCount,
    int FallbackGeneralCount,
    int ResolvedThreadCount,
    IReadOnlyList<string> FailedThreadResolutions);