// -----------------------------------------------------------------------
// <copyright file="TaskStatusPresentation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

using Material.Icons;

namespace DevAgents.Desktop.Services;

internal static class TaskStatusPresentation
{
    internal static TaskDisplayStatus Resolve(TaskOverview overview)
    {
        return overview.Status switch
        {
            PreparedTaskStatus.Cancelled => TaskDisplayStatus.Cancelled,
            PreparedTaskStatus.Done => TaskDisplayStatus.Done,
            _ when overview.Task.IsDone => TaskDisplayStatus.Done,
            PreparedTaskStatus.NeedsConfirmation => TaskDisplayStatus.NeedsConfirmation,
            PreparedTaskStatus.Paused => TaskDisplayStatus.Paused,
            PreparedTaskStatus.Backlog => TaskDisplayStatus.Backlog,
            _ when overview.Task.Current.ConfirmationItems is { Count: > 0, } => TaskDisplayStatus.NeedsConfirmation,
            _ when overview.Task.Current.Prerequisites.Count > 0 => TaskDisplayStatus.Blocked,
            _ => ResolveQueued(overview.Task),
        };
    }

    internal static bool HasReadinessWarning(TaskOverview overview)
    {
        return !overview.IsSample && !string.IsNullOrEmpty(overview.Blocker)
            && Resolve(overview) is TaskDisplayStatus.Backlog or TaskDisplayStatus.Queued or TaskDisplayStatus.Paused;
    }

    internal static TaskDisplayStatus Resolve(PreparedTask task)
    {
        return task.LastControlAction switch
        {
            TaskControlAction.Cancel => TaskDisplayStatus.Cancelled,
            _ when task.IsDone => TaskDisplayStatus.Done,
            _ when task.Current.ConfirmationItems is { Count: > 0, } => TaskDisplayStatus.NeedsConfirmation,
            TaskControlAction.Pause => TaskDisplayStatus.Paused,
            _ when task.QueueOrder is null => TaskDisplayStatus.Backlog,
            _ when task.Current.Prerequisites.Count > 0 => TaskDisplayStatus.Blocked,
            _ => ResolveQueued(task),
        };
    }

    private static TaskDisplayStatus ResolveQueued(PreparedTask task)
    {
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
            TaskWorkflowAttemptState.Failed or TaskWorkflowAttemptState.Interrupted => TaskDisplayStatus.Failed,
            _ => TaskDisplayStatus.Queued,
        };
    }

    internal static bool IsValidationPrimary(object? row)
    {
        var status = row switch
        {
            TaskOverview overview => Resolve(overview),
            AggregateTaskItem aggregate => Resolve(aggregate.Task),
            PreparedTask task => Resolve(task),
            TaskDisplayStatus display => display,
            _ => (TaskDisplayStatus?)null,
        };
        return status == TaskDisplayStatus.NeedsConfirmation;
    }

    internal static TaskControlAction PrimaryAction(object? row)
    {
        var status = row switch
        {
            TaskOverview overview => Resolve(overview),
            AggregateTaskItem aggregate => Resolve(aggregate.Task),
            PreparedTask task => Resolve(task),
            TaskDisplayStatus display => display,
            _ => (TaskDisplayStatus?)null,
        };
        return status is TaskDisplayStatus.Backlog or TaskDisplayStatus.Paused or TaskDisplayStatus.Failed
            or TaskDisplayStatus.Blocked
            ? TaskControlAction.Start : TaskControlAction.Pause;
    }

    internal static string Text(TaskDisplayStatus? status)
    {
        return status switch
        {
            TaskDisplayStatus.Backlog => Localization.Tasks.Backlog,
            TaskDisplayStatus.NeedsConfirmation => Localization.Tasks.NeedsConfirmation,
            TaskDisplayStatus.Queued => Localization.Tasks.QueuedStatus,
            TaskDisplayStatus.Running => Localization.Common.Running,
            TaskDisplayStatus.NeedsInput => Localization.Tasks.WaitingForHuman,
            TaskDisplayStatus.Blocked => Localization.Tasks.Blocked,
            TaskDisplayStatus.Paused => Localization.Tasks.Paused,
            TaskDisplayStatus.Failed => Localization.Tasks.Failed,
            TaskDisplayStatus.Done => Localization.Tasks.Done,
            TaskDisplayStatus.Cancelled => Localization.Tasks.Cancelled,
            _ => Localization.Tasks.AllActive,
        };
    }

    internal static MaterialIconKind Icon(TaskDisplayStatus? status)
    {
        return status switch
        {
            TaskDisplayStatus.Backlog => MaterialIconKind.CircleOutline,
            TaskDisplayStatus.NeedsConfirmation => MaterialIconKind.ClipboardAlertOutline,
            TaskDisplayStatus.Queued => MaterialIconKind.ClockOutline,
            TaskDisplayStatus.Running => MaterialIconKind.PlayCircleOutline,
            TaskDisplayStatus.NeedsInput => MaterialIconKind.AccountAlertOutline,
            TaskDisplayStatus.Blocked => MaterialIconKind.LockOutline,
            TaskDisplayStatus.Paused => MaterialIconKind.PauseCircleOutline,
            TaskDisplayStatus.Failed => MaterialIconKind.AlertCircleOutline,
            TaskDisplayStatus.Done => MaterialIconKind.CheckCircleOutline,
            TaskDisplayStatus.Cancelled => MaterialIconKind.CloseCircleOutline,
            _ => MaterialIconKind.ViewListOutline,
        };
    }

    internal static IBrush Brush(TaskDisplayStatus? status)
    {
        return status switch
        {
            TaskDisplayStatus.Queued => ThemeBrushes.StatusInfo,
            TaskDisplayStatus.Running or TaskDisplayStatus.Done => ThemeBrushes.StatusSuccess,
            TaskDisplayStatus.NeedsInput or TaskDisplayStatus.NeedsConfirmation => ThemeBrushes.StatusWarning,
            TaskDisplayStatus.Blocked or TaskDisplayStatus.Failed => ThemeBrushes.StatusDanger,
            _ => ThemeBrushes.StatusNeutral,
        };
    }
}