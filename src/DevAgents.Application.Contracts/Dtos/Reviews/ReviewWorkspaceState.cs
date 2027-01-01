// -----------------------------------------------------------------------
// <copyright file="ReviewWorkspaceState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ReviewWorkspaceState(
    RepositoryIdentity Project,
    long NativePullRequestId,
    int NativePullRequestNumber,
    Uri NativeUrl,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ManagedReviewId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LatestObservedHeadSha,
    IReadOnlyList<ReviewRound> Rounds)
{
    [JsonIgnore]
    public ReviewRound? LatestRound
    {
        get
        {
            return Rounds.Count > 0 ? Rounds[^1] : null;
        }
    }

    [JsonIgnore]
    public bool HasNewCommitsSinceLatestRound
    {
        get
        {
            return LatestRound is { } latest
                && !string.IsNullOrWhiteSpace(LatestObservedHeadSha)
                && !string.Equals(latest.HeadSha, LatestObservedHeadSha, StringComparison.OrdinalIgnoreCase);
        }
    }

    [JsonIgnore]
    public ReviewExecutionStatus ExecutionStatus
    {
        get
        {
            return ReviewTransitions.Status(LatestRound?.Stage);
        }
    }
}