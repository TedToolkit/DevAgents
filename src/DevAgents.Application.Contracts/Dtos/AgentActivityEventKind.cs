// -----------------------------------------------------------------------
// <copyright file="AgentActivityEventKind.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Classifies deterministic Agent milestones, outputs, and attention requests.</summary>
public enum AgentActivityEventKind
{
    IssueDefinitionGenerated = 0,

    IssueAnalysisNeedsInput = 1,

    IssueAnalysisFailed = 2,

    TasksPrepared = 3,

    TaskPreparationNeedsInput = 4,

    TaskPreparationFailed = 5,

    TaskStarted = 6,

    TaskPaused = 7,

    TaskResumed = 8,

    TaskCanceled = 9,

    TaskRetried = 10,

    TaskCompleted = 11,

    TaskFailed = 12,

    ProposalPendingApproval = 13,

    ProposalApproved = 14,

    ProposalRejected = 15,

    ProposalSuperseded = 16,

    ChatReplyReceived = 17,

    TaskResumedAfterRestart = 18,

    TaskRecoveryNeedsAttention = 19,

    TaskPreparationNeedsConfirmation = 20,

    TaskPreparationCanceled = 21,

    TaskValidationPassed = 22,

    TaskValidationNeedsConfirmation = 23,
}