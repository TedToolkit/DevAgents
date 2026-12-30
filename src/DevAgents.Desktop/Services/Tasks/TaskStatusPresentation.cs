// -----------------------------------------------------------------------
// <copyright file="TaskStatusPresentation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

using Material.Icons;

namespace DevAgents.Desktop.Services;

internal static class TaskStatusPresentation
{
    internal static bool IsArchived(TaskDisplayStatus status)
    {
        return status is TaskDisplayStatus.Done or TaskDisplayStatus.Cancelled;
    }

    internal static TaskDisplayStatus Resolve(TaskOverview overview)
    {
        return overview.Status switch
        {
            PreparedTaskStatus.Cancelled => TaskDisplayStatus.Cancelled,
            PreparedTaskStatus.Done => TaskDisplayStatus.Done,
            _ when overview.Task.IsDone => TaskDisplayStatus.Done,
            _ when overview.Task.NeedsDeliveryInput => TaskDisplayStatus.NeedsInput,
            PreparedTaskStatus.Delivering => TaskDisplayStatus.Delivering,
            _ when overview.Task.IsDelivering => TaskDisplayStatus.Delivering,
            PreparedTaskStatus.Blocked when overview.Task.Current.Prerequisites.Count > 0 => TaskDisplayStatus.Blocked,
            _ when overview.IsRunning => TaskDisplayStatus.Running,
            PreparedTaskStatus.NeedsConfirmation => TaskDisplayStatus.NeedsConfirmation,
            PreparedTaskStatus.Paused => TaskDisplayStatus.Paused,
            PreparedTaskStatus.Backlog => TaskDisplayStatus.Backlog,
            _ when overview.Task.Current.ConfirmationItems is { Count: > 0, } => TaskDisplayStatus.NeedsConfirmation,
            _ when overview.Task.Current.Prerequisites.Count > 0 => TaskDisplayStatus.Blocked,
            _ => ResolveQueued(overview.Task),
        };
    }

    internal static int DefaultDetailTab(TaskOverview overview)
    {
        return Resolve(overview) switch
        {
            TaskDisplayStatus.NeedsInput when overview.Task.Delivery?.DeliveryPhase == TaskDeliveryPhases.AWAITING_APPROVAL
                => TaskDetailTabIndex.DELIVERY,
            TaskDisplayStatus.Delivering => TaskDetailTabIndex.DELIVERY,
            TaskDisplayStatus.Done when overview.Task.Delivery is not null => TaskDetailTabIndex.DELIVERY,
            TaskDisplayStatus.Queued
                or TaskDisplayStatus.Running
                or TaskDisplayStatus.Paused
                or TaskDisplayStatus.NeedsInput
                or TaskDisplayStatus.Failed
                or TaskDisplayStatus.Done => TaskDetailTabIndex.WORKFLOW,
            TaskDisplayStatus.Cancelled when overview.Task.WorkflowRevisions is { Count: > 0, } => TaskDetailTabIndex.WORKFLOW,
            TaskDisplayStatus.Blocked when overview.Task.WorkflowRevisions?.Any(item =>
                item.DefinitionRevision == overview.Task.Current.Revision) == true => TaskDetailTabIndex.WORKFLOW,
            _ => TaskDetailTabIndex.OVERVIEW,
        };
    }

    internal static TaskDisplayStatus Resolve(AggregateTaskItem item)
    {
        var resolved = Resolve(item.Task);
        if (item.IsRunning && resolved is not (TaskDisplayStatus.Cancelled or TaskDisplayStatus.Done
            or TaskDisplayStatus.Blocked or TaskDisplayStatus.Delivering))
        {
            return TaskDisplayStatus.Running;
        }

        return resolved;
    }

    internal static TaskDisplayStatus Resolve(PreparedTask task, IReadOnlyList<PreparedTask>? projectTasks = null)
    {
        if (task.LastControlAction == TaskControlAction.Cancel)
        {
            return TaskDisplayStatus.Cancelled;
        }

        if (task.IsDone)
        {
            return TaskDisplayStatus.Done;
        }

        if (task.NeedsDeliveryInput)
        {
            return TaskDisplayStatus.NeedsInput;
        }

        if (task.IsDelivering)
        {
            return TaskDisplayStatus.Delivering;
        }

        if (projectTasks is not null && HasCancelledPrerequisite(task, projectTasks))
        {
            return TaskDisplayStatus.Blocked;
        }

        return task.LastControlAction switch
        {
            _ when task.Current.ConfirmationItems is { Count: > 0, } => TaskDisplayStatus.NeedsConfirmation,
            TaskControlAction.Pause => TaskDisplayStatus.Paused,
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
            AggregateTaskItem aggregate => Resolve(aggregate),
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
            AggregateTaskItem aggregate => Resolve(aggregate),
            PreparedTask task => Resolve(task),
            TaskDisplayStatus display => display,
            _ => (TaskDisplayStatus?)null,
        };
        return status is TaskDisplayStatus.Backlog or TaskDisplayStatus.Paused or TaskDisplayStatus.Failed
            or TaskDisplayStatus.Blocked
            ? TaskControlAction.Start : TaskControlAction.Pause;
    }

    internal static string Text(PreparedTaskStatus status)
    {
        return status switch
        {
            PreparedTaskStatus.Backlog => Localization.Tasks.Backlog,
            PreparedTaskStatus.Ready => Localization.Tasks.Ready,
            PreparedTaskStatus.Paused => Localization.Tasks.Paused,
            PreparedTaskStatus.Cancelled => Localization.Tasks.Cancelled,
            _ => Localization.Tasks.Blocked,
        };
    }

    internal static string Text(PreparationStatus status)
    {
        return status switch
        {
            PreparationStatus.Preparing => Localization.Tasks.Preparing,
            PreparationStatus.Prepared => Localization.Tasks.Prepared,
            PreparationStatus.NoAction => Localization.Tasks.NoTasks,
            PreparationStatus.NeedsInput => Localization.Tasks.NeedsInput,
            PreparationStatus.Interrupted => Localization.Tasks.Interrupted,
            _ => Localization.Tasks.Failed,
        };
    }

    internal static string Text(PreparationCheck check)
    {
        return check switch
        {
            PreparationCheck.SourceAuthority => Localization.Tasks.CheckSourceAuthority,
            PreparationCheck.TargetContext => Localization.Tasks.CheckTargetContext,
            PreparationCheck.Coverage => Localization.Tasks.CheckCoverage,
            PreparationCheck.UniqueIdentityAndIntent => Localization.Tasks.CheckUniqueIdentityAndIntent,
            PreparationCheck.PrerequisiteGraph => Localization.Tasks.CheckPrerequisiteGraph,
            PreparationCheck.AtomicAdmission => Localization.Tasks.CheckAtomicAdmission,
            PreparationCheck.AtomicPreparation => Localization.Tasks.CheckAtomicPreparation,
            PreparationCheck.StructuredPlannerResult => Localization.Tasks.CheckStructuredPlannerResult,
            PreparationCheck.ExistingCoverage => Localization.Tasks.CheckExistingCoverage,
            _ => check.ToString(),
        };
    }

    internal static string Text(TaskDisplayStatus? status)
    {
        return status switch
        {
            TaskDisplayStatus.Backlog => Localization.Tasks.Backlog,
            TaskDisplayStatus.NeedsConfirmation => Localization.Tasks.NeedsConfirmation,
            TaskDisplayStatus.Queued => Localization.Tasks.QueuedStatus,
            TaskDisplayStatus.Running => Localization.Common.Running,
            TaskDisplayStatus.Delivering => Localization.Tasks.Delivering,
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
            TaskDisplayStatus.Delivering => MaterialIconKind.SourcePull,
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
            TaskDisplayStatus.Queued or TaskDisplayStatus.Delivering => ThemeBrushes.StatusInfo,
            TaskDisplayStatus.Running or TaskDisplayStatus.Done => ThemeBrushes.StatusSuccess,
            TaskDisplayStatus.NeedsInput or TaskDisplayStatus.NeedsConfirmation => ThemeBrushes.StatusWarning,
            TaskDisplayStatus.Blocked or TaskDisplayStatus.Failed => ThemeBrushes.StatusDanger,
            _ => ThemeBrushes.StatusNeutral,
        };
    }

    internal static string Description(TaskDisplayStatus status)
    {
        return status switch
        {
            TaskDisplayStatus.Backlog => Localization.Tasks.StatusFlowBacklog,
            TaskDisplayStatus.NeedsConfirmation => Localization.Tasks.ConfirmationItemsDescription,
            TaskDisplayStatus.Queued => Localization.Tasks.StatusFlowQueued,
            TaskDisplayStatus.Blocked => Localization.Tasks.StatusFlowBlocked,
            TaskDisplayStatus.Running => Localization.Tasks.StatusFlowRunning,
            TaskDisplayStatus.Delivering => Localization.Tasks.StatusFlowDelivering,
            TaskDisplayStatus.NeedsInput => Localization.Tasks.StatusFlowNeedsInput,
            TaskDisplayStatus.Paused => Localization.Tasks.StatusFlowPaused,
            TaskDisplayStatus.Failed => Localization.Tasks.StatusFlowFailed,
            TaskDisplayStatus.Done => Localization.Tasks.StatusFlowDone,
            TaskDisplayStatus.Cancelled => Localization.Tasks.StatusFlowCancelled,
            _ => "",
        };
    }

    internal static string ActionsHint(TaskDisplayStatus status)
    {
        return status switch
        {
            TaskDisplayStatus.NeedsConfirmation =>
                $"{Localization.Tasks.ConfirmAndSave} → {Localization.Tasks.Backlog}"
                + $"  ·  {Localization.Tasks.CancelTask} → {Localization.Tasks.Cancelled}",
            TaskDisplayStatus.Backlog =>
                $"{Localization.Tasks.Start} → {Localization.Tasks.QueuedStatus} / {Localization.Tasks.Blocked}"
                + $"  ·  {Localization.Tasks.CancelTask} → {Localization.Tasks.Cancelled}",
            TaskDisplayStatus.Paused =>
                $"{Localization.Tasks.Start} → {Localization.Tasks.QueuedStatus}"
                + $"  ·  {Localization.Tasks.CancelTask} → {Localization.Tasks.Cancelled}",
            TaskDisplayStatus.Blocked =>
                $"{Localization.Tasks.CancelTask} → {Localization.Tasks.Cancelled}",
            TaskDisplayStatus.Failed =>
                $"{Localization.Tasks.Start} → {Localization.Tasks.QueuedStatus}"
                + $"  ·  {Localization.Tasks.Pause} → {Localization.Tasks.Paused}"
                + $"  ·  {Localization.Tasks.CancelTask} → {Localization.Tasks.Cancelled}",
            TaskDisplayStatus.Queued or TaskDisplayStatus.Running or TaskDisplayStatus.Delivering or TaskDisplayStatus.NeedsInput =>
                $"{Localization.Tasks.Pause} → {Localization.Tasks.Paused}"
                + $"  ·  {Localization.Tasks.CancelTask} → {Localization.Tasks.Cancelled}",
            _ => "",
        };
    }
}