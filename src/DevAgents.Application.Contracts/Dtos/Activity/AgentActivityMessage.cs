// -----------------------------------------------------------------------
// <copyright file="AgentActivityMessage.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Structured, runtime-neutral Agent broadcast entry for the status bar activity feed.</summary>
/// <param name="Id"></param>
/// <param name="Timestamp"></param>
/// <param name="AgentRole"></param>
/// <param name="EventKind"></param>
/// <param name="Attention"></param>
/// <param name="Target"></param>
/// <param name="ReplacementKey"></param>
/// <param name="SubjectTitle"></param>
/// <param name="Count"></param>
/// <param name="Detail"></param>
/// <param name="IsRead"></param>
/// <param name="IsSample"></param>
public sealed record AgentActivityMessage(
    Guid Id,
    DateTimeOffset Timestamp,
    AgentActivityRole AgentRole,
    AgentActivityEventKind EventKind,
    AgentActivityAttention Attention,
    AgentActivityTarget Target,
    string? ReplacementKey = null,
    string? SubjectTitle = null,
    int? Count = null,
    string? Detail = null,
    bool IsRead = false,
    bool IsSample = false);