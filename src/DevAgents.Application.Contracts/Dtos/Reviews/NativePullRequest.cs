// -----------------------------------------------------------------------
// <copyright file="NativePullRequest.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record NativePullRequest(
    long Id,
    int Number,
    string Title,
    string? Body,
    Uri Url,
    string State,
    string SourceBranch,
    string TargetBranch,
    string? HeadSha,
    bool IsDraft,
    IReadOnlyList<NativeAccount> Reviewers,
    IReadOnlyList<NativeAccount> Assignees,
    IReadOnlyList<NativeLabel> Labels,
    NativeMilestone? Milestone,
    DateTimeOffset UpdatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NativeAccount? Author = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? CreatedAt { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Uri? SourceRepositoryUrl { get; init; }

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
            return string.Equals(State, "open", StringComparison.OrdinalIgnoreCase)
                || string.Equals(State, "opened", StringComparison.OrdinalIgnoreCase);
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