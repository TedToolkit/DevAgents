// -----------------------------------------------------------------------
// <copyright file="TaskReviewFindingPayload.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Agents.Review;

public sealed record TaskReviewFindingPayload(
    string Severity,
    string FilePath,
    string Summary,
    string? SuggestedFix = null,
    string? Title = null,
    int? StartLine = null,
    int? EndLine = null,
    string? DiffSide = null,
    string? Fingerprint = null,
    string? Category = null);