// -----------------------------------------------------------------------
// <copyright file="AgentRunRequest.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Runtimes;

public sealed record AgentRunRequest(
    string WorkingDirectory, string Prompt, RuntimePreference Preference, string AccountKey, bool IsInteractive,
    JsonElement? OutputSchema = null, string? CredentialVariable = null, string? ProfileDirectory = null,
    AgentEffect AllowedEffects = AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode,
    string? ResumeSessionId = null, TimeSpan? StallTimeout = null, bool ArchiveSessionAfterCompletion = true,
    RuntimeAccountProfile? Profile = null, IReadOnlyList<ChatImage>? Images = null)
{
    public string SessionTitle { get; init; } = "[DevAgents] Analysis";
}