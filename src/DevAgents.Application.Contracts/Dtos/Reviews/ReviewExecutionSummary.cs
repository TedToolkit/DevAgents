// -----------------------------------------------------------------------
// <copyright file="ReviewExecutionSummary.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ReviewExecutionSummary(
    Guid ProjectStateId,
    RepositoryIdentity Project,
    int PullRequestNumber,
    ReviewExecutionStatus Status,
    int? CurrentRoundNumber,
    string? StageMessage,
    DateTimeOffset UpdatedAt,
    bool HasIsolatedWorktree = false);