// -----------------------------------------------------------------------
// <copyright file="TaskReviewPayload.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Agents.Review;

public sealed record TaskReviewPayload(
    string Verdict,
    string Summary,
    IReadOnlyList<TaskReviewFindingPayload>? Findings = null,
    IReadOnlyList<ReviewThreadEvaluationPayload>? ThreadEvaluations = null,
    IReadOnlyList<string>? MissingItems = null);