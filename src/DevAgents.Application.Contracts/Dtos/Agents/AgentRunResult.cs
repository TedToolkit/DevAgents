// -----------------------------------------------------------------------
// <copyright file="AgentRunResult.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record AgentRunResult(
    RuntimeKind Runtime, string? ModelId, string? ReasoningEffort, string? SessionId, string? RunId,
    AgentRunStatus Status, bool IsPartial, string? FinalResponse, IReadOnlyList<AgentToolCall> ToolCalls, string? Diagnostic,
    AgentTokenUsage? TokenUsage = null, string? ProfileDirectory = null)
{
    /// <summary>A runtime schema check rejected an otherwise completed response.</summary>
    [JsonIgnore]
    public bool InvalidStructuredOutput { get; init; }
}