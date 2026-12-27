// -----------------------------------------------------------------------
// <copyright file="ChatModeDefinition.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ChatModeDefinition(
    ChatModeId Id,
    ChatModeInputRequirement InputRequirement,
    ChatModeExecutionKind ExecutionKind,
    bool IsDefault,
    bool ShowAsQuickPreset,
    string IconKey,
    string SlashCommand,
    string ContextRecipeSummary,
    AgentRole? PreferredRole = null);