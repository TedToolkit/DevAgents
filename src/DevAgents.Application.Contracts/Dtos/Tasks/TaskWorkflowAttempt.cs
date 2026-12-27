// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowAttempt.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record TaskWorkflowAttempt(int Number, TaskWorkflowAttemptState State, TaskWorkflowActor Actor, DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    string? CandidateRevision, string? Summary, IReadOnlyList<TaskWorkflowEvidence> Evidence,
    RuntimeKind? Runtime = null, string? ModelId = null, string? SessionId = null, string? RunId = null,
    string? ReasoningEffort = null, AgentTokenUsage? TokenUsage = null);