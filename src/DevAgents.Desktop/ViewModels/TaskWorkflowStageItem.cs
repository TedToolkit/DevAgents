// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowStageItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;

using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class TaskWorkflowStageItem(TaskWorkflowStage stage) : ObservableObject
{
    public TaskWorkflowStage Stage { get; } = stage;

    public TaskWorkflowAttempt? Latest { get; } = stage.Attempts.Count > 0 ? stage.Attempts[^1] : null;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public TimeSpan? RecordedDuration { get; } =
        TaskWorkflowDurationConverter.Total(stage.Attempts.Select(TaskWorkflowDurationConverter.Recorded));

    public string DurationText
    {
        get
        {
            return TaskWorkflowDurationConverter.Format(RecordedDuration);
        }
    }

    public bool HasAttempts
    {
        get
        {
            return Stage.Attempts.Count > 0;
        }
    }

    public string DisplayTitle
    {
        get
        {
            return Stage.Title switch
            {
                "Task Completeness Validation" => Localization.Tasks.StageValidation,
                "Acceptance · Red" => "Acceptance test",
                "Acceptance · Verify" => "Verify acceptance",
                "Red · Regression test" => "Regression test",
                "Green · Code" => "Implement",
                _ => Stage.Title,
            };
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
            return Stage.Kind switch
            {
                TaskWorkflowStageKind.Planning => MaterialIconKind.ClipboardTextOutline,
                TaskWorkflowStageKind.AcceptanceTest or TaskWorkflowStageKind.Test => MaterialIconKind.TestTube,
                TaskWorkflowStageKind.Implementation => MaterialIconKind.CodeBraces,
                TaskWorkflowStageKind.Refactoring => MaterialIconKind.AutoFix,
                TaskWorkflowStageKind.Verification => MaterialIconKind.CheckDecagramOutline,
                TaskWorkflowStageKind.Review => MaterialIconKind.EyeOutline,
                TaskWorkflowStageKind.IssueCoordination => MaterialIconKind.LinkVariant,
                TaskWorkflowStageKind.Delivery => MaterialIconKind.PackageVariantClosed,
                _ => MaterialIconKind.CircleOutline,
            };
        }
    }

    public IBrush KindBrush
    {
        get
        {
            return Stage.Kind switch
            {
                TaskWorkflowStageKind.AcceptanceTest or TaskWorkflowStageKind.Test => ThemeBrushes.StatusDanger,
                TaskWorkflowStageKind.Implementation => ThemeBrushes.StatusSuccess,
                TaskWorkflowStageKind.Refactoring => ThemeBrushes.StatusInfo,
                _ => ThemeBrushes.StatusNeutral,
            };
        }
    }

    public IBrush Brush
    {
        get
        {
            return Latest?.State switch
            {
                TaskWorkflowAttemptState.Running => ThemeBrushes.StatusInfo,
                TaskWorkflowAttemptState.Passed => ThemeBrushes.StatusSuccess,
                TaskWorkflowAttemptState.Failed => ThemeBrushes.StatusDanger,
                TaskWorkflowAttemptState.NeedsInput => ThemeBrushes.StatusWarning,
                _ => ThemeBrushes.StatusNeutral,
            };
        }
    }
}