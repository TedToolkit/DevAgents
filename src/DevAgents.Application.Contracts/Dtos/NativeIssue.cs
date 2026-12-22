// -----------------------------------------------------------------------
// <copyright file="NativeIssue.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record NativeIssue(long Id, int Number, string Title, string? Body, Uri Url, string State, string? StateReason,
    IReadOnlyList<NativeAccount> Assignees, IReadOnlyList<NativeLabel> Labels, NativeMilestone? Milestone, DateTimeOffset UpdatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NativeAccount? Author = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IssueType { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IssueTypeColor { get; init; }

    [JsonIgnore]
    public bool IsOpen
    {
        get
        {
            return State == "open";
        }
    }

    [JsonIgnore]
    public DateTimeOffset UpdatedAtLocal
    {
        get
        {
            return UpdatedAt.ToLocalTime();
        }
    }
}