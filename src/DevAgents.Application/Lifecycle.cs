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
        return TaskMachine.GetDestination(state, trigger);
    }

    internal static ReviewExecutionStatus Advance(ReviewExecutionStatus state, LifecycleTrigger trigger)
    {
        return ReviewMachine.GetDestination(state, trigger);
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
        var from = previous.AnalysisState;
        var to = updated.AnalysisState;
        if (from == to)
        {
            return;
        }

        new AnalysisMachine(from) { Previous = previous, Updated = updated, }.Fire(to);
    }
}