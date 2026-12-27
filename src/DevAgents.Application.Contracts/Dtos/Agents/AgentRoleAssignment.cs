// -----------------------------------------------------------------------
// <copyright file="AgentRoleAssignment.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record AgentRoleAssignment(
    AgentRole Role,
    Guid? ProfileId = null,
    RuntimeKind? Runtime = null,
    string? ModelId = null,
    string? ReasoningEffort = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<AgentModelSelection>? Fallbacks = null)
{
    public IReadOnlyList<AgentModelSelection> ResolveCandidates()
    {
        var primary = new AgentModelSelection(ProfileId, Runtime, ModelId, ReasoningEffort);
        return Fallbacks is { Count: > 0, }
            ? [primary, .. Fallbacks,]
            : [primary,];
    }
}