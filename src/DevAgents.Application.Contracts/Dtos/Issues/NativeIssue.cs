// -----------------------------------------------------------------------
// <copyright file="NativeIssue.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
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

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<NativeIssueField>? Fields { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeIssueRelationships? Relationships { get; init; }

    [JsonIgnore]
    public bool HasFields
    {
        get
        {
            return Fields is { Count: > 0, };
        }
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? CreatedAt { get; init; }

    [JsonIgnore]
    public DateTime? CreatedAtLocal
    {
        get
        {
            return CreatedAt?.LocalDateTime;
        }
    }

    [JsonIgnore]
    public bool IsOpen
    {
        get
        {
            return State == "open";
        }
    }

    [JsonIgnore]
    public string UpdatedLocalDateQuery
    {
        get
        {
            return UpdatedAt.LocalDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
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