// -----------------------------------------------------------------------
// <copyright file="AiRunDiagnosticRecord.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Diagnostics;

public sealed record AiRunDiagnosticRecord(
    int SchemaVersion,
    string DiagnosticRunId,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    long DurationMs,
    string WorkingDirectory,
    string Priority,
    bool IsInteractive,
    AgentDiagnosticContext? Context,
    RuntimeKind? Runtime,
    string? ModelId,
    string? ReasoningEffort,
    string? SessionId,
    string? ProviderRunId,
    string Status,
    bool IsPartial,
    AgentTokenUsage? TokenUsage,
    int PromptLength,
    string Prompt,
    string? FinalResponse,
    string? Diagnostic,
    string? ExceptionType,
    string? ExceptionMessage,
    IReadOnlyList<AiRunDiagnosticToolCall> ToolCalls);