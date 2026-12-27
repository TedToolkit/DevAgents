// -----------------------------------------------------------------------
// <copyright file="PreparationAttempt.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record PreparationAttempt(DateTimeOffset StartedAt, RuntimeKind? Runtime, string? ModelId,
    string? SessionId, string? RunId, string? Diagnostic, string? ReasoningEffort = null,
    IReadOnlyList<AgentToolCall>? ToolCalls = null, IReadOnlyList<PreparationTarget>? Targets = null,
    string? StructuredProposal = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<PreparationClarificationReference>? Clarifications = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<IssueDefinitionReference>? IssueDefinitions = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BatchProposal = null);