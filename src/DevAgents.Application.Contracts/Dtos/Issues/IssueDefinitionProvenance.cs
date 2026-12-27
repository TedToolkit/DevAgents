// -----------------------------------------------------------------------
// <copyright file="IssueDefinitionProvenance.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record IssueDefinitionProvenance(DateTimeOffset CreatedAt, string Branch, string? TargetRevision,
    RuntimeKind? Runtime, string? ModelId, string? SessionId, string? RunId, string? Guidance,
    IReadOnlyList<AgentToolCall> ToolCalls, bool Imported)
{
    public string? ContextDigest { get; init; }

    public string? LegacyInventoryDigest { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeIssueDiscussion? Discussion { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IssueAnnotation? Annotation { get; init; }
}