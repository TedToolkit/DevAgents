// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryRecord.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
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