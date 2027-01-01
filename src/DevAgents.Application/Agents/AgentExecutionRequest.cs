// -----------------------------------------------------------------------
// <copyright file="AgentExecutionRequest.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Diagnostics;

namespace DevAgents.Application.Agents;

public sealed record AgentExecutionRequest(
    string WorkingDirectory,
    string Prompt,
    AgentExecutionPriority Priority,
    IProgress<AgentRunEvent>? Progress = null,
    JsonElement? OutputSchema = null,
    string? CredentialVariable = null,
    AgentRoleAssignment? RoleAssignment = null,
    DispatchPermit? Permit = null,
    string? ResumeSessionId = null,
    TimeSpan? StallTimeout = null,
    bool IsInteractive = true,
    bool? ArchiveSessionAfterCompletion = null,
    RuntimeKind? ResumeSessionRuntime = null,
    string? ResumeSessionProfileDirectory = null,
    AgentDiagnosticContext? DiagnosticContext = null,
    IReadOnlyList<ChatImage>? Images = null);