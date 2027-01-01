// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowAttempt.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record TaskWorkflowAttempt(int Number, TaskWorkflowAttemptState State, TaskWorkflowActor Actor, DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    string? CandidateRevision, string? Summary, IReadOnlyList<TaskWorkflowEvidence> Evidence,
    RuntimeKind? Runtime = null, string? ModelId = null, string? SessionId = null, string? RunId = null,
    string? ReasoningEffort = null, AgentTokenUsage? TokenUsage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? AttemptId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SessionProfileDirectory = null);