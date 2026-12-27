// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowStatePresentation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

using Material.Icons;

namespace DevAgents.Desktop.Services;

internal static class TaskWorkflowStatePresentation
{
    internal static TaskWorkflowStageDisplayState Resolve(TaskWorkflowAttemptState? state, bool isPendingUpstreamRework = false)
    {
        if (isPendingUpstreamRework
            && state is TaskWorkflowAttemptState.Failed
                or TaskWorkflowAttemptState.Interrupted
                or TaskWorkflowAttemptState.ChangesRequested)
        {
            return TaskWorkflowStageDisplayState.PendingRerun;
        }

        return state switch
        {
            TaskWorkflowAttemptState.Running => TaskWorkflowStageDisplayState.Running,
            TaskWorkflowAttemptState.Passed => TaskWorkflowStageDisplayState.Passed,
            TaskWorkflowAttemptState.Failed => TaskWorkflowStageDisplayState.Failed,
            TaskWorkflowAttemptState.NeedsInput => TaskWorkflowStageDisplayState.NeedsInput,
            TaskWorkflowAttemptState.Interrupted => TaskWorkflowStageDisplayState.Interrupted,
            TaskWorkflowAttemptState.ChangesRequested => TaskWorkflowStageDisplayState.ChangesRequested,
            _ => TaskWorkflowStageDisplayState.NotStarted,
        };
    }

    internal static string Text(TaskWorkflowStageDisplayState state)
    {
        return state switch
        {
            TaskWorkflowStageDisplayState.Running => Localization.Common.Running,
            TaskWorkflowStageDisplayState.Passed => Localization.Tasks.Passed,
            TaskWorkflowStageDisplayState.Failed => Localization.Tasks.Failed,
            TaskWorkflowStageDisplayState.NeedsInput => Localization.Tasks.WaitingForHuman,
            TaskWorkflowStageDisplayState.Interrupted => Localization.Tasks.Interrupted,
            TaskWorkflowStageDisplayState.PendingRerun => Localization.Tasks.PendingRerun,
            TaskWorkflowStageDisplayState.ChangesRequested => Localization.Tasks.ChangesRequested,
            _ => Localization.Tasks.NotStarted,
        };
    }

    internal static string Tooltip(TaskWorkflowStageDisplayState state)
    {
        return state switch
        {
            TaskWorkflowStageDisplayState.Running => Localization.Tasks.StageStatusTooltipRunning,
            TaskWorkflowStageDisplayState.Passed => Localization.Tasks.StageStatusTooltipPassed,
            TaskWorkflowStageDisplayState.Failed => Localization.Tasks.StageStatusTooltipFailed,
            TaskWorkflowStageDisplayState.NeedsInput => Localization.Tasks.StageStatusTooltipNeedsInput,
            TaskWorkflowStageDisplayState.Interrupted => Localization.Tasks.StageStatusTooltipInterrupted,
            TaskWorkflowStageDisplayState.PendingRerun => Localization.Tasks.StageStatusTooltipPendingRerun,
            TaskWorkflowStageDisplayState.ChangesRequested => Localization.Tasks.StageStatusTooltipChangesRequested,
            _ => Localization.Tasks.StageStatusTooltipNotStarted,
        };
    }

    internal static MaterialIconKind Icon(TaskWorkflowStageDisplayState state)
    {
        return state switch
        {
            TaskWorkflowStageDisplayState.Running => MaterialIconKind.PlayCircleOutline,
            TaskWorkflowStageDisplayState.Passed => MaterialIconKind.CheckCircleOutline,
            TaskWorkflowStageDisplayState.Failed => MaterialIconKind.AlertCircleOutline,
            TaskWorkflowStageDisplayState.NeedsInput => MaterialIconKind.AccountAlertOutline,
            TaskWorkflowStageDisplayState.Interrupted => MaterialIconKind.PauseCircleOutline,
            TaskWorkflowStageDisplayState.PendingRerun => MaterialIconKind.ClockOutline,
            TaskWorkflowStageDisplayState.ChangesRequested => MaterialIconKind.CommentEditOutline,
            _ => MaterialIconKind.CircleOutline,
        };
    }

    internal static IBrush Brush(TaskWorkflowStageDisplayState state)
    {
        return state switch
        {
            TaskWorkflowStageDisplayState.Running => ThemeBrushes.StatusInfo,
            TaskWorkflowStageDisplayState.Passed => ThemeBrushes.StatusSuccess,
            TaskWorkflowStageDisplayState.Failed => ThemeBrushes.StatusDanger,
            TaskWorkflowStageDisplayState.NeedsInput or TaskWorkflowStageDisplayState.ChangesRequested => ThemeBrushes.StatusWarning,
            TaskWorkflowStageDisplayState.PendingRerun => ThemeBrushes.StatusInfo,
            _ => ThemeBrushes.StatusNeutral,
        };
    }
}