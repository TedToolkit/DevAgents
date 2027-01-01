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
        LifecycleEdge<TaskDisplayStatus>.FromRoutes(TaskMachine.Transitions, IsCore);

    private static bool IsCore(TaskDisplayStatus source, LifecycleTrigger trigger)
    {
        return trigger switch
        {
            LifecycleTrigger.Pause or LifecycleTrigger.Cancel or LifecycleTrigger.Clarify => false,
            LifecycleTrigger.Block => source == TaskDisplayStatus.Backlog,
            LifecycleTrigger.Fail => source == TaskDisplayStatus.Running,
            LifecycleTrigger.RequestInput => source != TaskDisplayStatus.Queued,
            _ => true,
        };
    }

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