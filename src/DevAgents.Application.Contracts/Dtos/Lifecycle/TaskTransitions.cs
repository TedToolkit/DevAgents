// -----------------------------------------------------------------------
// <copyright file="TaskTransitions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public static class TaskTransitions
{
    public static IReadOnlyList<LifecycleEdge<TaskDisplayStatus>> Edges { get; } =
        Array.AsReadOnly<LifecycleEdge<TaskDisplayStatus>>(
        [
            new(TaskDisplayStatus.NeedsConfirmation, LifecycleTrigger.Validate, TaskDisplayStatus.Backlog, true),
            new(TaskDisplayStatus.NeedsConfirmation, LifecycleTrigger.ValidateAndStart, TaskDisplayStatus.Queued, true),
            new(TaskDisplayStatus.Backlog, LifecycleTrigger.Start, TaskDisplayStatus.Queued, true),
            new(TaskDisplayStatus.Backlog, LifecycleTrigger.Block, TaskDisplayStatus.Blocked, true),
            new(TaskDisplayStatus.Paused, LifecycleTrigger.Resume, TaskDisplayStatus.Queued, true),
            new(TaskDisplayStatus.Blocked, LifecycleTrigger.Unblock, TaskDisplayStatus.Queued, true),
            new(TaskDisplayStatus.Queued, LifecycleTrigger.Dispatch, TaskDisplayStatus.Running, true),
            new(TaskDisplayStatus.Running, LifecycleTrigger.RequestInput, TaskDisplayStatus.NeedsInput, true),
            new(TaskDisplayStatus.NeedsInput, LifecycleTrigger.SupplyInput, TaskDisplayStatus.Queued, true),
            new(TaskDisplayStatus.Running, LifecycleTrigger.Deliver, TaskDisplayStatus.Delivering, true),
            new(TaskDisplayStatus.Delivering, LifecycleTrigger.Complete, TaskDisplayStatus.Done, true),
            new(TaskDisplayStatus.Delivering, LifecycleTrigger.Rework, TaskDisplayStatus.Running, true),
            new(TaskDisplayStatus.Delivering, LifecycleTrigger.RequestInput, TaskDisplayStatus.NeedsInput, true),
            new(TaskDisplayStatus.Running, LifecycleTrigger.Fail, TaskDisplayStatus.Failed, true),
            new(TaskDisplayStatus.Failed, LifecycleTrigger.Retry, TaskDisplayStatus.Queued, true),
            new(TaskDisplayStatus.Queued, LifecycleTrigger.Block, TaskDisplayStatus.Blocked, false),
            new(TaskDisplayStatus.Queued, LifecycleTrigger.RequestInput, TaskDisplayStatus.NeedsInput, false),
            new(TaskDisplayStatus.Queued, LifecycleTrigger.Fail, TaskDisplayStatus.Failed, false),
            new(TaskDisplayStatus.Paused, LifecycleTrigger.Block, TaskDisplayStatus.Blocked, false),
            new(TaskDisplayStatus.Queued, LifecycleTrigger.Pause, TaskDisplayStatus.Paused, false),
            new(TaskDisplayStatus.Running, LifecycleTrigger.Pause, TaskDisplayStatus.Paused, false),
            new(TaskDisplayStatus.Delivering, LifecycleTrigger.Pause, TaskDisplayStatus.Paused, false),
            new(TaskDisplayStatus.NeedsInput, LifecycleTrigger.Pause, TaskDisplayStatus.Paused, false),
            new(TaskDisplayStatus.Failed, LifecycleTrigger.Pause, TaskDisplayStatus.Paused, false),
            new(TaskDisplayStatus.Backlog, LifecycleTrigger.Cancel, TaskDisplayStatus.Cancelled, false),
            new(TaskDisplayStatus.Paused, LifecycleTrigger.Cancel, TaskDisplayStatus.Cancelled, false),
            new(TaskDisplayStatus.Queued, LifecycleTrigger.Cancel, TaskDisplayStatus.Cancelled, false),
            new(TaskDisplayStatus.Blocked, LifecycleTrigger.Cancel, TaskDisplayStatus.Cancelled, false),
            new(TaskDisplayStatus.Running, LifecycleTrigger.Cancel, TaskDisplayStatus.Cancelled, false),
            new(TaskDisplayStatus.Delivering, LifecycleTrigger.Cancel, TaskDisplayStatus.Cancelled, false),
            new(TaskDisplayStatus.NeedsInput, LifecycleTrigger.Cancel, TaskDisplayStatus.Cancelled, false),
            new(TaskDisplayStatus.NeedsConfirmation, LifecycleTrigger.Cancel, TaskDisplayStatus.Cancelled, false),
            new(TaskDisplayStatus.Running, LifecycleTrigger.Clarify, TaskDisplayStatus.NeedsConfirmation, false),
            new(TaskDisplayStatus.Failed, LifecycleTrigger.Cancel, TaskDisplayStatus.Cancelled, false),
        ]);

    public static LifecycleTrigger? ControlTrigger(TaskDisplayStatus state, TaskControlAction action)
    {
        return action switch
        {
            TaskControlAction.Start when state == TaskDisplayStatus.Backlog => LifecycleTrigger.Start,
            TaskControlAction.Start when state == TaskDisplayStatus.Paused => LifecycleTrigger.Resume,
            TaskControlAction.Start when state == TaskDisplayStatus.Failed => LifecycleTrigger.Retry,
            TaskControlAction.Pause => LifecycleTrigger.Pause,
            TaskControlAction.Cancel => LifecycleTrigger.Cancel,
            _ => null,
        };
    }

    public static bool CanControl(TaskDisplayStatus state, TaskControlAction action)
    {
        return ControlTrigger(state, action) is { } trigger && Allows(state, trigger);
    }

    public static bool Allows(TaskDisplayStatus state, LifecycleTrigger trigger)
    {
        return Edges.Any(edge => edge.From == state && edge.Trigger == trigger);
    }
}