// -----------------------------------------------------------------------
// <copyright file="TaskReviewPayload.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Agents.Review;

public sealed record TaskReviewPayload(
    string Verdict,
    string Summary,
    IReadOnlyList<TaskReviewFindingPayload>? Findings = null);