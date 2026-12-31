// -----------------------------------------------------------------------
// <copyright file="TaskStatusSnapshot.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Projects the latest applicable control, dependencies and evidence without persisting another status.</summary>
public static class TaskStatusSnapshot
{
    public static TaskDisplayStatus Resolve(PreparedTask task, IReadOnlyList<PreparedTask>? projectTasks = null)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (task.LastControlAction == TaskControlAction.Cancel)
        {
            return TaskDisplayStatus.Cancelled;
        }

        if (task.IsDone)
        {
            return TaskDisplayStatus.Done;
        }

        if (projectTasks is not null && HasCancelledPrerequisite(task, projectTasks))
        {
            return TaskDisplayStatus.Blocked;
        }

        return task.LastControlAction switch
        {
            _ when task.Current.ConfirmationItems is { Count: > 0, } => TaskDisplayStatus.NeedsConfirmation,
            TaskControlAction.Pause => TaskDisplayStatus.Paused,
            _ when task.NeedsDeliveryInput => TaskDisplayStatus.NeedsInput,
            _ when task.IsDelivering => TaskDisplayStatus.Delivering,
            _ when task.QueueOrder is null || task.HasUnstartedQueueEntry => TaskDisplayStatus.Backlog,
            _ when HasPendingPrerequisite(task, projectTasks) => TaskDisplayStatus.Blocked,
            _ => ResolveQueued(task),
        };
    }

    private static bool HasCancelledPrerequisite(PreparedTask task, IReadOnlyList<PreparedTask> projectTasks)
    {
        return task.Current.Prerequisites.Any(prereq => prereq.TaskId is { } depId
            && projectTasks.FirstOrDefault(item => item.Id == depId)?.LastControlAction == TaskControlAction.Cancel);
    }

    private static bool HasPendingPrerequisite(PreparedTask task, IReadOnlyList<PreparedTask>? projectTasks)
    {
        if (task.Current.Prerequisites.Count == 0)
        {
            return false;
        }

        if (projectTasks is null)
        {
            return true;
        }

        return task.Current.Prerequisites.Any(prereq =>
            prereq.TaskId is not { } depId
            || projectTasks.FirstOrDefault(item => item.Id == depId) is not { } dep
            || !dep.IsDone);
    }

    public static TaskDisplayStatus ResolveQueued(PreparedTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        var workflow = task.WorkflowRevisions?.LastOrDefault(item => item.DefinitionRevision == task.Current.Revision);
        if (workflow is null)
        {
            return TaskDisplayStatus.Queued;
        }

        var attempt = workflow.Stages.Concat(workflow.Slices.SelectMany(item => item.Stages))
            .SelectMany(stage => stage.Attempts).OrderBy(item => item.StartedAt).ThenBy(item => item.Number).LastOrDefault();
        var started = task.ControlHistory?.LastOrDefault(item => item.Action == TaskControlAction.Start
            && item.DefinitionRevision == task.Current.Revision);
        if (attempt is null || (started is not null && (attempt.FinishedAt ?? attempt.StartedAt) < started.At))
        {
            return TaskDisplayStatus.Queued;
        }

        return attempt.State switch
        {
            TaskWorkflowAttemptState.NeedsInput => TaskDisplayStatus.NeedsInput,
            TaskWorkflowAttemptState.Interrupted => TaskDisplayStatus.Paused,
            TaskWorkflowAttemptState.Failed => TaskDisplayStatus.Failed,
            _ => TaskDisplayStatus.Queued,
        };
    }
}