// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowStageItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Media;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class TaskWorkflowStageItem : ObservableObject
{
    public TaskWorkflowStageItem(TaskWorkflowStage stage)
    {
        Stage = stage;
        Latest = stage.Attempts.Count > 0 ? stage.Attempts[^1] : null;
        RecordedDuration = TaskWorkflowDurationConverter.Total(stage.Attempts.Select(TaskWorkflowDurationConverter.Recorded));
        DurationText = TaskWorkflowDurationConverter.Format(RecordedDuration);
        LatestExecutorText = Latest is null ? "" : TaskWorkflowAttemptItem.FormatExecutor(Latest);
        LatestTimeRangeText = Latest is null ? "" : TaskWorkflowAttemptItem.FormatTimeRange(Latest);
        LatestRevisionText = Latest is null ? "" : TaskWorkflowAttemptItem.FormatMeaningfulRevision(Latest.CandidateRevision);
        LatestSummaryText = ResolveSummaryText(Latest, Stage.Kind);
        LatestEvidenceItems = BuildEvidenceItems(Latest, LatestSummaryText);
        AttemptHistory = stage.Attempts.Reverse().Select(item => new TaskWorkflowAttemptItem(item)).ToArray();
    }

    public TaskWorkflowStage Stage { get; }

    public TaskWorkflowAttempt? Latest { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public TimeSpan? RecordedDuration { get; private set; }

    public string DurationText { get; private set; }

    internal bool HasRunningAttempt
    {
        get
        {
            return Stage.Attempts.Any(attempt => attempt.State == TaskWorkflowAttemptState.Running && attempt.FinishedAt is null);
        }
    }

    internal void RefreshLiveDuration()
    {
        if (!HasRunningAttempt)
        {
            return;
        }

        RecordedDuration = TaskWorkflowDurationConverter.Total(Stage.Attempts.Select(TaskWorkflowDurationConverter.Recorded));
        DurationText = TaskWorkflowDurationConverter.Format(RecordedDuration);
        OnPropertyChanged(nameof(DurationText));
    }

    public string LatestExecutorText { get; }

    public string LatestTimeRangeText { get; }

    public string LatestRevisionText { get; }

    public bool HasLatestRevision
    {
        get
        {
            return !string.IsNullOrEmpty(LatestRevisionText);
        }
    }

    public string LatestSummaryText { get; }

    public IReadOnlyList<TaskWorkflowEvidenceItem> LatestEvidenceItems { get; }

    public bool HasLatestEvidence
    {
        get
        {
            return LatestEvidenceItems.Count > 0;
        }
    }

    public IReadOnlyList<TaskWorkflowAttemptItem> AttemptHistory { get; }

    public bool HasMultipleAttempts
    {
        get
        {
            return Stage.Attempts.Count > 1;
        }
    }

    public string AttemptHistoryHeader
    {
        get
        {
            return Localization.Tasks.StageRunHistory.Replace(
                "{0}", Stage.Attempts.Count.ToString(CultureInfo.CurrentCulture), StringComparison.Ordinal);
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

    public string StageDescription
    {
        get
        {
            return Stage.Kind switch
            {
                TaskWorkflowStageKind.Validation => Localization.Tasks.StageDescValidation,
                TaskWorkflowStageKind.Planning => Localization.Tasks.StageDescPlanning,
                TaskWorkflowStageKind.AcceptanceTest or TaskWorkflowStageKind.Test => Localization.Tasks.StageDescTest,
                TaskWorkflowStageKind.Implementation => Localization.Tasks.StageDescImplementation,
                TaskWorkflowStageKind.Refactoring => Localization.Tasks.StageDescRefactoring,
                TaskWorkflowStageKind.Verification => Localization.Tasks.StageDescVerification,
                TaskWorkflowStageKind.Review => Localization.Tasks.StageDescReview,
                TaskWorkflowStageKind.Delivery => Localization.Tasks.StageDescDelivery,
                _ => Localization.Tasks.StageDescDefault,
            };
        }
    }

    public string OutcomeHeader
    {
        get
        {
            return Latest?.State switch
            {
                TaskWorkflowAttemptState.Failed => Localization.Tasks.StageOutcomeFailure,
                TaskWorkflowAttemptState.NeedsInput => Localization.Tasks.StageOutcomeNeedsInput,
                TaskWorkflowAttemptState.Running => Localization.Tasks.StageOutcomeRunning,
                TaskWorkflowAttemptState.Interrupted => Localization.Tasks.StageOutcomeInterrupted,
                _ => Localization.Tasks.StageOutcomeSummary,
            };
        }
    }

    public string State
    {
        get
        {
            return TaskWorkflowAttemptItem.FormatState(Latest?.State);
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
            return TaskWorkflowAttemptItem.FormatStateBrush(Latest?.State);
        }
    }

    private static string ResolveSummaryText(TaskWorkflowAttempt? latest, TaskWorkflowStageKind kind)
    {
        if (latest is null)
        {
            return "";
        }

        if (!string.IsNullOrWhiteSpace(latest.Summary))
        {
            return latest.Summary.Trim();
        }

        return kind switch
        {
            TaskWorkflowStageKind.Validation => Localization.Tasks.StageDescValidation,
            TaskWorkflowStageKind.Planning => Localization.Tasks.StageDescPlanning,
            TaskWorkflowStageKind.Verification => Localization.Tasks.StageDescVerification,
            TaskWorkflowStageKind.Review => Localization.Tasks.StageDescReview,
            TaskWorkflowStageKind.Delivery => Localization.Tasks.StageDescDelivery,
            _ => Localization.Tasks.StageDescDefault,
        };
    }

    private static TaskWorkflowEvidenceItem[] BuildEvidenceItems(TaskWorkflowAttempt? latest, string summaryText)
    {
        if (latest is null || latest.Evidence.Count == 0)
        {
            return Array.Empty<TaskWorkflowEvidenceItem>();
        }

        return latest.Evidence
            .Select(item => new TaskWorkflowEvidenceItem(item))
            .Where(item => !string.Equals(item.Summary, summaryText, StringComparison.Ordinal) || item.HasReference)
            .ToArray();
    }
}