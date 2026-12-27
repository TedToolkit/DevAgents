// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryRecord.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record TaskDeliveryRecord(
    string BranchName,
    string WorktreePath,
    TaskDeliveryMode Mode,
    int? PullRequestNumber = null,
    Uri? PullRequestUrl = null,
    bool IsDraft = true,
    string? State = null,
    string? LastCommitSha = null,
    double TotalDurationSeconds = 0,
    string? SummaryMarkdown = null,
    DateTimeOffset? UpdatedAt = null);