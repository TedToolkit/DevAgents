// -----------------------------------------------------------------------
// <copyright file="ChatModeId.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum ChatModeId
{
    Ask = 0,

    RecentDigest = 1,

    BacklogTriage = 2,

    DraftIssue = 3,

    AnalyzeIssueDefinition = 4,

    FollowUpIssue = 5,

    ExplainBlockers = 6,

    ReviseTask = 7,

    ClarifyPreparation = 8,

    SummarizeFindings = 9,

    AuditSetup = 10,

    AuditSettings = 11,

    AuditBranch = 12,

    PlanProject = 13,
}