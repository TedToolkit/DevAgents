// -----------------------------------------------------------------------
// <copyright file="Lifecycle.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

using Stateless;

namespace DevAgents.Application;

/// <summary>Each command works on one snapshot under its existing storage claim. No machine survives the command.</summary>
internal static class Lifecycle
{
    internal static StateMachine<T, LifecycleTrigger> Create<T>(T state, IReadOnlyList<LifecycleEdge<T>> edges)
        where T : struct, Enum
    {
        var machine = new StateMachine<T, LifecycleTrigger>(state);
        foreach (var edge in edges)
        {
            machine.Configure(edge.From).Permit(edge.Trigger, edge.To);
        }

        return machine;
    }

    internal static TaskDisplayStatus Control(TaskDisplayStatus state, TaskControlAction action)
    {
        var machine = Create(state, TaskTransitions.Edges);
        var trigger = TaskTransitions.ControlTrigger(state, action)
            ?? throw new InvalidOperationException($"Cannot {action} a Task in {state}.");
        machine.Fire(trigger);
        return machine.State;
    }

    internal static TaskWorkflowAttemptState Finish(TaskWorkflowAttemptState current, TaskWorkflowAttemptState outcome)
    {
        var machine = new StateMachine<TaskWorkflowAttemptState, TaskWorkflowAttemptState>(current);
        Permit(machine, TaskWorkflowAttemptState.Running, TaskWorkflowAttemptState.Passed, TaskWorkflowAttemptState.Failed,
            TaskWorkflowAttemptState.Interrupted, TaskWorkflowAttemptState.NeedsInput, TaskWorkflowAttemptState.ChangesRequested);
        machine.Fire(outcome);
        return machine.State;
    }

    internal static void Prepare(PreparationStatus current, PreparationStatus next)
    {
        if (current == next)
        {
            return;
        }

        var machine = new StateMachine<PreparationStatus, PreparationStatus>(current);
        Permit(machine, PreparationStatus.Preparing, PreparationStatus.Prepared, PreparationStatus.NeedsInput,
            PreparationStatus.NoAction, PreparationStatus.Failed, PreparationStatus.Interrupted);
        Permit(machine, PreparationStatus.NeedsInput, PreparationStatus.Preparing, PreparationStatus.Prepared);
        Permit(machine, PreparationStatus.Failed, PreparationStatus.Preparing);
        Permit(machine, PreparationStatus.Interrupted, PreparationStatus.Preparing);
        machine.Fire(next);
    }

    internal static void Analyze(ManagedIssue previous, ManagedIssue updated)
    {
        if (previous.AnalysisState == updated.AnalysisState)
        {
            return;
        }

        var current = previous.AnalysisState;
        var machine = new StateMachine<ManagedIssueAnalysisState, ManagedIssueAnalysisState>(current);
        Permit(machine, current, ManagedIssueAnalysisState.Stale, ManagedIssueAnalysisState.Failed);

        // A refresh may restore a previously verified version. Changing the answer set needs a new definition.
        if (previous.Current != updated.Current || current is ManagedIssueAnalysisState.Stale or ManagedIssueAnalysisState.Failed)
        {
            Permit(machine, current, ManagedIssueAnalysisState.Ready, ManagedIssueAnalysisState.NeedsInput);
        }

        if (previous.Current is null && current is ManagedIssueAnalysisState.Failed or ManagedIssueAnalysisState.Stale)
        {
            Permit(machine, current, ManagedIssueAnalysisState.Missing);
        }

        machine.Fire(updated.AnalysisState);
    }

    internal static void Permit<T>(StateMachine<T, T> machine, T from, params T[] destinations)
        where T : notnull
    {
        foreach (var to in destinations)
        {
            if (!EqualityComparer<T>.Default.Equals(from, to))
            {
                machine.Configure(from).Permit(to, to);
            }
        }
    }
}