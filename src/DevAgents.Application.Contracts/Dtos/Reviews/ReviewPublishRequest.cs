// -----------------------------------------------------------------------
// <copyright file="ReviewPublishRequest.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ReviewPublishRequest(
    int RoundNumber,
    string ExpectedHeadSha,
    string Summary,
    ReviewVerdict Verdict,
    IReadOnlyList<ReviewFindingTriageInput> SelectedFindings,
    IReadOnlyList<string> ThreadIdsToResolve,
    bool AllowForceWhenHeadChanged = false);