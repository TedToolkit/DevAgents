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
    internal static TaskDisplayStatus Control(TaskDisplayStatus state, TaskControlAction action)
    {
        var trigger = TaskTransitions.ControlTrigger(state, action)
            ?? throw new InvalidOperationException($"Cannot {action} a Task in {state}.");
        return Advance(state, trigger);
    }

    internal static TaskDisplayStatus Advance(TaskDisplayStatus state, LifecycleTrigger trigger)
    {
        var machine = new TaskMachine(state);
        machine.Fire(trigger);
        return machine.State;
    }

    internal static ReviewExecutionStatus Advance(ReviewExecutionStatus state, LifecycleTrigger trigger)
    {
        var machine = new ReviewMachine(state);
        machine.Fire(trigger);
        return machine.State;
    }

    internal static TaskWorkflowAttemptState Finish(TaskWorkflowAttemptState current, TaskWorkflowAttemptState outcome)
    {
        AttemptMachine.EnsureTransition(current, outcome);
        return outcome;
    }

    internal static void Prepare(PreparationStatus current, PreparationStatus next)
    {
        if (current == next)
        {
            return;
        }

        PreparationMachine.EnsureTransition(current, next);
    }

    internal static void Analyze(ManagedIssue previous, ManagedIssue updated)
    {
        if (previous.AnalysisState == updated.AnalysisState)
        {
            return;
        }

        var machine = new AnalysisMachine(previous.AnalysisState);
        switch (updated.AnalysisState)
        {
            case ManagedIssueAnalysisState.Stale:
                machine.Stale();
                break;

            case ManagedIssueAnalysisState.Failed:
                machine.Failed();
                break;

            case ManagedIssueAnalysisState.Missing:
                machine.Missing(previous.Current is null);
                break;

            case ManagedIssueAnalysisState.Ready:
                machine.Ready(previous.Current != updated.Current);
                break;

            case ManagedIssueAnalysisState.NeedsInput:
                machine.NeedsInput(previous.Current != updated.Current);
                break;

            default:
                throw new InvalidOperationException($"Unknown analysis state {updated.AnalysisState}.");
        }
    }
}