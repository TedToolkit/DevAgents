// -----------------------------------------------------------------------
// <copyright file="Lifecycle.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

using TedToolkit.Orchestration.StateMachine;

namespace DevAgents.Application;

internal static class Lifecycle
{
    internal static void Complete(in ValueTask transition)
    {
        // Snapshot validation uses synchronous guards and no async hooks. Never block a storage claim.
        if (!transition.IsCompleted)
        {
            throw new InvalidOperationException("Snapshot transitions must complete synchronously.");
        }

        transition.GetAwaiter().GetResult();
    }

    internal static TaskDisplayStatus Control(TaskDisplayStatus state, TaskControlAction action)
    {
        var trigger = TaskTransitions.ControlTrigger(state, action)
            ?? throw new InvalidOperationException($"Cannot {action} a Task in {state}.");
        return Advance(state, trigger);
    }

    internal static TaskDisplayStatus Advance(TaskDisplayStatus state, LifecycleTrigger trigger)
    {
        var machine = new TaskMachine(state);
        Complete(trigger switch
        {
            LifecycleTrigger.Validate => machine.ValidateAsync(),
            LifecycleTrigger.ValidateAndStart => machine.ValidateAndStartAsync(),
            LifecycleTrigger.Start => machine.StartAsync(),
            LifecycleTrigger.Block => machine.BlockAsync(),
            LifecycleTrigger.Resume => machine.ResumeAsync(),
            LifecycleTrigger.Unblock => machine.UnblockAsync(),
            LifecycleTrigger.Dispatch => machine.DispatchAsync(),
            LifecycleTrigger.RequestInput => machine.RequestInputAsync(),
            LifecycleTrigger.SupplyInput => machine.SupplyInputAsync(),
            LifecycleTrigger.Deliver => machine.DeliverAsync(),
            LifecycleTrigger.Complete => machine.CompleteAsync(),
            LifecycleTrigger.Rework => machine.ReworkAsync(),
            LifecycleTrigger.Fail => machine.FailAsync(),
            LifecycleTrigger.Retry => machine.RetryAsync(),
            LifecycleTrigger.Pause => machine.PauseAsync(),
            LifecycleTrigger.Cancel => machine.CancelAsync(),
            LifecycleTrigger.Clarify => machine.ClarifyAsync(),
            _ => throw new InvalidOperationException($"Cannot {trigger} a Task in {state}."),
        });
        return machine.State;
    }

    internal static ReviewExecutionStatus Advance(ReviewExecutionStatus state, LifecycleTrigger trigger)
    {
        var machine = new ReviewMachine(state);
        Complete(trigger switch
        {
            LifecycleTrigger.Start => machine.StartAsync(),
            LifecycleTrigger.Dispatch => machine.DispatchAsync(),
            LifecycleTrigger.FinishReview => machine.FinishReviewAsync(),
            LifecycleTrigger.Publish => machine.PublishAsync(),
            LifecycleTrigger.ConfirmPublication => machine.ConfirmPublicationAsync(),
            LifecycleTrigger.Fail => machine.FailAsync(),
            LifecycleTrigger.Retry => machine.RetryAsync(),
            LifecycleTrigger.Pause => machine.PauseAsync(),
            LifecycleTrigger.Resume => machine.ResumeAsync(),
            LifecycleTrigger.Cancel => machine.CancelAsync(),
            LifecycleTrigger.ReReview => machine.ReReviewAsync(),
            LifecycleTrigger.Defer => machine.DeferAsync(),
            _ => throw new InvalidOperationException($"Cannot {trigger} a Review in {state}."),
        });
        return machine.State;
    }

    internal static TaskWorkflowAttemptState Finish(TaskWorkflowAttemptState current, TaskWorkflowAttemptState outcome)
    {
        RequireRoute(AttemptMachine.Transitions, current, outcome);
        return outcome;
    }

    internal static void Prepare(PreparationStatus current, PreparationStatus next)
    {
        if (current == next)
        {
            return;
        }

        RequireRoute(PreparationMachine.Transitions, current, next);
    }

    /// <summary>Checks a snapshot against routes without guards, fallbacks or lifecycle callbacks.</summary>
    internal static void RequireRoute<T>(IReadOnlyList<TransitionMetadata<T>> routes, T current, T next)
        where T : struct, Enum
    {
        if (routes.Allows(current, next))
        {
            return;
        }

        throw new InvalidOperationException($"Invalid {typeof(T).Name} transition from {current} to {next}.");
    }

    internal static void Analyze(ManagedIssue previous, ManagedIssue updated)
    {
        if (previous.AnalysisState == updated.AnalysisState)
        {
            return;
        }

        var machine = new AnalysisMachine(previous.AnalysisState);
        Complete(updated.AnalysisState switch
        {
            ManagedIssueAnalysisState.Stale => machine.StaleAsync(),
            ManagedIssueAnalysisState.Failed => machine.FailedAsync(),
            ManagedIssueAnalysisState.Missing => machine.MissingAsync(previous.Current is null),
            ManagedIssueAnalysisState.Ready => machine.ReadyAsync(previous.Current != updated.Current),
            ManagedIssueAnalysisState.NeedsInput => machine.NeedsInputAsync(previous.Current != updated.Current),
            _ => throw new InvalidOperationException($"Unknown analysis state {updated.AnalysisState}."),
        });
    }
}