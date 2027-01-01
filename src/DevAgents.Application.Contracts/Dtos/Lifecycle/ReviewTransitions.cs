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
        LifecycleEdge<ReviewExecutionStatus>.FromRoutes(ReviewMachine.Transitions, IsCore);

    private static bool IsCore(ReviewExecutionStatus source, LifecycleTrigger trigger)
    {
        return trigger switch
        {
            LifecycleTrigger.ReReview or LifecycleTrigger.Defer => false,
            LifecycleTrigger.Pause => source == ReviewExecutionStatus.Queued,
            LifecycleTrigger.Fail => source == ReviewExecutionStatus.Running,
            LifecycleTrigger.Cancel => source == ReviewExecutionStatus.Paused,
            _ => true,
        };
    }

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
        return TryGetPublicationStatus(stage, out _);
    }

    internal static bool TryGetPublicationStatus(ReviewRoundStage stage, out ReviewExecutionStatus destination)
    {
        var status = Status(stage);

        // A manually synchronized snapshot can be triaged without an AI run.
        if (stage == ReviewRoundStage.Synced)
        {
            status = ReviewMachine.GetDestination(status, LifecycleTrigger.FinishReview);
        }

        return ReviewMachine.TryGetDestination(status, LifecycleTrigger.Publish, out destination);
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
        return ReviewMachine.TryGetDestination(state, trigger, out _);
    }
}