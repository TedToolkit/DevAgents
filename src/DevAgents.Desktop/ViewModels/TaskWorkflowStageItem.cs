// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowStageItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class TaskWorkflowStageItem(TaskWorkflowStage stage) : ObservableObject
{
    public TaskWorkflowStage Stage { get; } = stage;

    public TaskWorkflowAttempt? Latest { get; } = stage.Attempts.Count > 0 ? stage.Attempts[^1] : null;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public bool HasAttempts
    {
        get
        {
            return Stage.Attempts.Count > 0;
        }
    }

    public string State
    {
        get
        {
            return Latest?.State switch
            {
                TaskWorkflowAttemptState.Running => Localization.Common.Running,
                TaskWorkflowAttemptState.Passed => Localization.Tasks.Passed,
                TaskWorkflowAttemptState.Failed => Localization.Tasks.Failed,
                TaskWorkflowAttemptState.Interrupted => Localization.Tasks.Interrupted,
                TaskWorkflowAttemptState.NeedsInput => Localization.Tasks.WaitingForHuman,
                _ => Localization.Tasks.NotStarted,
            };
        }
    }

    public MaterialIconKind Icon
    {
        get
        {
            return Latest?.State switch
            {
                TaskWorkflowAttemptState.Running => MaterialIconKind.PlayCircleOutline,
                TaskWorkflowAttemptState.Passed => MaterialIconKind.CheckCircleOutline,
                TaskWorkflowAttemptState.Failed => MaterialIconKind.AlertCircleOutline,
                TaskWorkflowAttemptState.Interrupted => MaterialIconKind.PauseCircleOutline,
                TaskWorkflowAttemptState.NeedsInput => MaterialIconKind.AccountAlertOutline,
                _ => MaterialIconKind.CircleOutline,
            };
        }
    }

    public IBrush Brush
    {
        get
        {
            return Latest?.State switch
            {
                TaskWorkflowAttemptState.Running => Brushes.RoyalBlue,
                TaskWorkflowAttemptState.Passed => Brushes.SeaGreen,
                TaskWorkflowAttemptState.Failed => Brushes.Firebrick,
                TaskWorkflowAttemptState.NeedsInput => Brushes.DarkGoldenrod,
                _ => Brushes.SlateGray,
            };
        }
    }
}