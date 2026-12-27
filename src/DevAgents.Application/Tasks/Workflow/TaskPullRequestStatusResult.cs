// -----------------------------------------------------------------------
// <copyright file="TaskPullRequestStatusResult.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

public sealed record TaskPullRequestStatusResult(
    int Number,
    Uri Url,
    bool IsDraft,
    string State,
    bool IsMerged,
    string? HeadSha,
    TaskPullRequestChecksState ChecksState,
    string? ChecksSummary,
    bool? Mergeable = null);