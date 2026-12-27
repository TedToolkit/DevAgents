// -----------------------------------------------------------------------
// <copyright file="PreparationQueueSnapshot.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record PreparationQueueSnapshot(
    int RunningCount,
    int WaitingCount,
    IReadOnlyList<PreparationQueueItem> Items,
    IReadOnlyList<PreparationQueueOutcome>? RecentOutcomes = null)
{
    public static PreparationQueueSnapshot Empty { get; } = new(0, 0, [], []);

    public int TotalCount
    {
        get
        {
            return RunningCount + WaitingCount;
        }
    }

    public int RecentFailureCount
    {
        get
        {
            return RecentOutcomes?.Count(item =>
                item.Status is PreparationStatus.Failed or PreparationStatus.Interrupted) ?? 0;
        }
    }
}