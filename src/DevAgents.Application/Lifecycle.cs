// -----------------------------------------------------------------------
// <copyright file="Lifecycle.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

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
        var machine = new AttemptMachine(current);
        Complete(outcome switch
        {
            TaskWorkflowAttemptState.Passed => machine.PassedAsync(),
            TaskWorkflowAttemptState.Failed => machine.FailedAsync(),
            TaskWorkflowAttemptState.Interrupted => machine.InterruptedAsync(),
            TaskWorkflowAttemptState.NeedsInput => machine.NeedsInputAsync(),
            TaskWorkflowAttemptState.ChangesRequested => machine.ChangesRequestedAsync(),
            _ => throw new InvalidOperationException($"Invalid attempt transition from {current} to {outcome}."),
        });
        return machine.State;
    }

    internal static void Prepare(PreparationStatus current, PreparationStatus next)
    {
        if (current == next)
        {
            return;
        }

        var machine = new PreparationMachine(current);
        Complete(next switch
        {
            PreparationStatus.Preparing => machine.PreparingAsync(),
            PreparationStatus.Prepared => machine.PreparedAsync(),
            PreparationStatus.NeedsInput => machine.NeedsInputAsync(),
            PreparationStatus.NoAction => machine.NoActionAsync(),
            PreparationStatus.Failed => machine.FailedAsync(),
            PreparationStatus.Interrupted => machine.InterruptedAsync(),
            _ => throw new InvalidOperationException($"Invalid preparation transition from {current} to {next}."),
        });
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