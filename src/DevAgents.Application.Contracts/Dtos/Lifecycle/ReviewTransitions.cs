// -----------------------------------------------------------------------
// <copyright file="ReviewTransitions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public static class ReviewTransitions
{
    public static IReadOnlyList<LifecycleEdge<ReviewExecutionStatus>> Edges { get; } =
        Array.AsReadOnly<LifecycleEdge<ReviewExecutionStatus>>(
        [
            new(ReviewExecutionStatus.Idle, LifecycleTrigger.Start, ReviewExecutionStatus.Queued, true),
            new(ReviewExecutionStatus.Queued, LifecycleTrigger.Dispatch, ReviewExecutionStatus.Running, true),
            new(ReviewExecutionStatus.Running, LifecycleTrigger.FinishReview, ReviewExecutionStatus.ReadyForTriage, true),
            new(ReviewExecutionStatus.ReadyForTriage, LifecycleTrigger.Publish, ReviewExecutionStatus.Publishing, true),
            new(ReviewExecutionStatus.Publishing, LifecycleTrigger.ConfirmPublication, ReviewExecutionStatus.Published, true),
            new(ReviewExecutionStatus.Running, LifecycleTrigger.Fail, ReviewExecutionStatus.Failed, true),
            new(ReviewExecutionStatus.Failed, LifecycleTrigger.Retry, ReviewExecutionStatus.Queued, true),
            new(ReviewExecutionStatus.Queued, LifecycleTrigger.Pause, ReviewExecutionStatus.Paused, true),
            new(ReviewExecutionStatus.Paused, LifecycleTrigger.Resume, ReviewExecutionStatus.Queued, true),
            new(ReviewExecutionStatus.Paused, LifecycleTrigger.Cancel, ReviewExecutionStatus.Cancelled, true),
            new(ReviewExecutionStatus.Queued, LifecycleTrigger.Cancel, ReviewExecutionStatus.Cancelled, false),
            new(ReviewExecutionStatus.Running, LifecycleTrigger.Pause, ReviewExecutionStatus.Paused, false),
            new(ReviewExecutionStatus.Running, LifecycleTrigger.Cancel, ReviewExecutionStatus.Cancelled, false),
            new(ReviewExecutionStatus.ReadyForTriage, LifecycleTrigger.ReReview, ReviewExecutionStatus.Queued, false),
            new(ReviewExecutionStatus.ReadyForTriage, LifecycleTrigger.Cancel, ReviewExecutionStatus.Cancelled, false),
            new(ReviewExecutionStatus.Failed, LifecycleTrigger.Cancel, ReviewExecutionStatus.Cancelled, false),
            new(ReviewExecutionStatus.Published, LifecycleTrigger.ReReview, ReviewExecutionStatus.Queued, false),
            new(ReviewExecutionStatus.Cancelled, LifecycleTrigger.ReReview, ReviewExecutionStatus.Queued, false),
            new(ReviewExecutionStatus.Publishing, LifecycleTrigger.Fail, ReviewExecutionStatus.Failed, false),
            new(ReviewExecutionStatus.Queued, LifecycleTrigger.Fail, ReviewExecutionStatus.Failed, false),
            new(ReviewExecutionStatus.Running, LifecycleTrigger.Defer, ReviewExecutionStatus.Queued, false),
        ]);

    public static ReviewExecutionStatus Status(ReviewRoundStage? stage)
    {
        return stage switch
        {
            null => ReviewExecutionStatus.Idle,
            ReviewRoundStage.Queued => ReviewExecutionStatus.Queued,
            ReviewRoundStage.Synced or ReviewRoundStage.RunningAiReview => ReviewExecutionStatus.Running,
            ReviewRoundStage.Paused => ReviewExecutionStatus.Paused,
            ReviewRoundStage.Triage => ReviewExecutionStatus.ReadyForTriage,
            ReviewRoundStage.Publishing => ReviewExecutionStatus.Publishing,
            ReviewRoundStage.Published => ReviewExecutionStatus.Published,
            ReviewRoundStage.Failed => ReviewExecutionStatus.Failed,
            ReviewRoundStage.Cancelled => ReviewExecutionStatus.Cancelled,
            _ => throw new ArgumentOutOfRangeException(nameof(stage)),
        };
    }

    public static bool CanTriage(ReviewRoundStage stage)
    {
        return stage == ReviewRoundStage.Synced || Allows(Status(stage), LifecycleTrigger.Publish);
    }

    public static LifecycleTrigger? StartTrigger(ReviewExecutionStatus status)
    {
        return status switch
        {
            ReviewExecutionStatus.Idle => LifecycleTrigger.Start,
            ReviewExecutionStatus.Paused => LifecycleTrigger.Resume,
            ReviewExecutionStatus.Failed => LifecycleTrigger.Retry,
            ReviewExecutionStatus.Cancelled or ReviewExecutionStatus.Published or ReviewExecutionStatus.ReadyForTriage
                => LifecycleTrigger.ReReview,
            _ => null,
        };
    }

    public static bool Allows(ReviewExecutionStatus state, LifecycleTrigger trigger)
    {
        return Edges.Any(edge => edge.From == state && edge.Trigger == trigger);
    }
}