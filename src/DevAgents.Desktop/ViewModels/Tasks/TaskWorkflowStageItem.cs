// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowStageItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class TaskWorkflowStageItem : ObservableObject
{
    public TaskWorkflowStageItem(
        TaskWorkflowStage stage,
        bool isPendingUpstreamRework = false,
        TaskWorkflowProfile? profile = null,
        string? sliceContext = null)
    {
        Stage = stage;
        Profile = profile;
        SliceContext = string.IsNullOrWhiteSpace(sliceContext) ? null : sliceContext.Trim();
        IsPendingUpstreamRework = isPendingUpstreamRework;
        Latest = stage.Attempts.Count > 0 ? stage.Attempts[^1] : null;
        DisplayState = TaskWorkflowStatePresentation.Resolve(Latest?.State, isPendingUpstreamRework);
        IsNotStarted = DisplayState == TaskWorkflowStageDisplayState.NotStarted;
        RecordedDuration = TaskWorkflowDurationConverter.Total(stage.Attempts.Select(TaskWorkflowDurationConverter.Recorded));
        DurationText = TaskWorkflowDurationConverter.Format(RecordedDuration);
        LatestExecutorText = Latest is null ? "" : TaskWorkflowAttemptItem.FormatExecutor(Latest);
        LatestRevisionText = Latest is null ? "" : TaskWorkflowAttemptItem.FormatMeaningfulRevision(Latest.CandidateRevision);
        LatestSummaryText = ResolveSummaryText(Latest, Stage.Kind);
        LatestEvidenceItems = BuildEvidenceItems(Latest, LatestSummaryText);

        // Chronological order (oldest -> newest at bottom), matching the Chat pane.
        var total = stage.Attempts.Count;
        AttemptHistory = stage.Attempts.Select(item => new TaskWorkflowAttemptItem(item, total)).ToArray();

        var totalUsage = AggregateTokenUsage(stage.Attempts);
        TokenSummaryText = TaskWorkflowAttemptItem.FormatCompactTokens(totalUsage);
        TokenBreakdownTooltip = TaskWorkflowAttemptItem.FormatTokenBreakdown(totalUsage);
    }

    public TaskWorkflowStage Stage { get; }

    public TaskWorkflowProfile? Profile { get; }

    public string? SliceContext { get; }

    public bool HasSliceContext
    {
        get
        {
            return !string.IsNullOrEmpty(SliceContext);
        }
    }

    public TaskWorkflowAttempt? Latest { get; }

    public bool IsPendingUpstreamRework { get; }

    public TaskWorkflowStageDisplayState DisplayState { get; }

    public bool IsNotStarted { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public TimeSpan? RecordedDuration { get; private set; }

    public string DurationText { get; private set; }

    public string TokenSummaryText { get; }

    public bool HasTokenSummary
    {
        get
        {
            return !string.IsNullOrEmpty(TokenSummaryText);
        }
    }

    public string TokenBreakdownTooltip { get; }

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
        foreach (var item in AttemptHistory)
        {
            item.RefreshLiveDuration();
        }
    }

    public string LatestExecutorText { get; }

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
            return Stage.Kind switch
            {
                TaskWorkflowStageKind.Validation => Localization.Tasks.StageValidation,
                TaskWorkflowStageKind.Planning => Localization.Tasks.WorkflowNodePlanning,
                TaskWorkflowStageKind.AcceptanceTest => Localization.Tasks.WorkflowNodeAcceptanceTest,
                TaskWorkflowStageKind.Test => Localization.Tasks.WorkflowNodeSliceTest,
                TaskWorkflowStageKind.Implementation when Profile == TaskWorkflowProfile.Documentation
                    => Localization.Tasks.WorkflowNodeDocImplement,
                TaskWorkflowStageKind.Implementation when Profile == TaskWorkflowProfile.Investigation
                    => Localization.Tasks.WorkflowNodeInvestigation,
                TaskWorkflowStageKind.Implementation => Localization.Tasks.WorkflowNodeSliceImplement,
                TaskWorkflowStageKind.Refactoring => Localization.Tasks.WorkflowNodeSliceRefactor,
                TaskWorkflowStageKind.Verification when HasSliceContext => Stage.Title,
                TaskWorkflowStageKind.Verification => Localization.Tasks.WorkflowNodeVerification,
                TaskWorkflowStageKind.Review => Localization.Tasks.WorkflowNodeReview,
                TaskWorkflowStageKind.Delivery => Localization.Tasks.Delivery,
                _ => Stage.Title,
            };
        }
    }

    public string AgentRoleLabel
    {
        get
        {
            return Stage.Kind switch
            {
                TaskWorkflowStageKind.Validation => Localization.Tasks.StageRoleValidation,
                TaskWorkflowStageKind.Planning => Localization.Tasks.StageRolePlanner,
                TaskWorkflowStageKind.AcceptanceTest
                    or TaskWorkflowStageKind.Test
                    or TaskWorkflowStageKind.Implementation
                    or TaskWorkflowStageKind.Refactoring => Localization.Tasks.StageRoleDeveloper,
                TaskWorkflowStageKind.Review => Localization.Tasks.StageRoleReviewer,
                TaskWorkflowStageKind.Verification
                    or TaskWorkflowStageKind.Delivery => Localization.Tasks.StageRoleHarness,
                _ => Localization.Tasks.StageActorAgent,
            };
        }
    }

    public MaterialIconKind AgentRoleIcon
    {
        get
        {
            return Stage.Kind switch
            {
                TaskWorkflowStageKind.Validation => MaterialIconKind.ClipboardCheckOutline,
                TaskWorkflowStageKind.Planning => MaterialIconKind.FormatListChecks,
                TaskWorkflowStageKind.AcceptanceTest
                    or TaskWorkflowStageKind.Test
                    or TaskWorkflowStageKind.Implementation
                    or TaskWorkflowStageKind.Refactoring => MaterialIconKind.CodeBraces,
                TaskWorkflowStageKind.Review => MaterialIconKind.EyeCheckOutline,
                TaskWorkflowStageKind.Verification
                    or TaskWorkflowStageKind.Delivery => MaterialIconKind.CogOutline,
                _ => MaterialIconKind.RobotOutline,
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
                TaskWorkflowStageKind.AcceptanceTest => Localization.Tasks.WorkflowNodeDescAcceptanceTest,
                TaskWorkflowStageKind.Test => Localization.Tasks.StageDescTest,
                TaskWorkflowStageKind.Implementation when Profile == TaskWorkflowProfile.Documentation
                    => Localization.Tasks.WorkflowNodeDescDocImplement,
                TaskWorkflowStageKind.Implementation when Profile == TaskWorkflowProfile.Investigation
                    => Localization.Tasks.WorkflowNodeDescInvestigation,
                TaskWorkflowStageKind.Implementation => Localization.Tasks.StageDescImplementation,
                TaskWorkflowStageKind.Refactoring => Localization.Tasks.StageDescRefactoring,
                TaskWorkflowStageKind.Verification => Localization.Tasks.StageDescVerification,
                TaskWorkflowStageKind.Review => Localization.Tasks.StageDescReview,
                TaskWorkflowStageKind.Delivery when Profile == TaskWorkflowProfile.Investigation
                    => Localization.Tasks.WorkflowNodeDescReportDelivery,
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
                TaskWorkflowAttemptState.ChangesRequested => Localization.Tasks.StageOutcomeReviewFeedback,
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
            return TaskWorkflowStatePresentation.Text(DisplayState);
        }
    }

    public MaterialIconKind StatusIcon
    {
        get
        {
            return TaskWorkflowStatePresentation.Icon(DisplayState);
        }
    }

    public string StatusTooltip
    {
        get
        {
            return TaskWorkflowStatePresentation.Tooltip(DisplayState);
        }
    }

    public MaterialIconKind Icon
    {
        get
        {
            return Stage.Kind switch
            {
                TaskWorkflowStageKind.Validation => MaterialIconKind.ClipboardCheckOutline,
                TaskWorkflowStageKind.Planning => MaterialIconKind.FormatListChecks,
                TaskWorkflowStageKind.AcceptanceTest or TaskWorkflowStageKind.Test => MaterialIconKind.FlaskOutline,
                TaskWorkflowStageKind.Implementation when Profile == TaskWorkflowProfile.Documentation
                    => MaterialIconKind.FileDocumentEditOutline,
                TaskWorkflowStageKind.Implementation when Profile == TaskWorkflowProfile.Investigation
                    => MaterialIconKind.Telescope,
                TaskWorkflowStageKind.Implementation => MaterialIconKind.CodeBraces,
                TaskWorkflowStageKind.Refactoring => MaterialIconKind.WrenchOutline,
                TaskWorkflowStageKind.Verification => MaterialIconKind.ShieldCheckOutline,
                TaskWorkflowStageKind.Review => MaterialIconKind.EyeCheckOutline,
                TaskWorkflowStageKind.IssueCoordination => MaterialIconKind.LinkVariant,
                TaskWorkflowStageKind.Delivery => MaterialIconKind.SourcePull,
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
                TaskWorkflowStageKind.Validation => ThemeBrushes.IconCategoryAi,
                TaskWorkflowStageKind.Planning => ThemeBrushes.IconCategoryAi,
                TaskWorkflowStageKind.AcceptanceTest or TaskWorkflowStageKind.Test => ThemeBrushes.IconCategoryDanger,
                TaskWorkflowStageKind.Implementation => ThemeBrushes.IconCategoryExecution,
                TaskWorkflowStageKind.Refactoring => ThemeBrushes.IconCategoryCode,
                TaskWorkflowStageKind.Verification => ThemeBrushes.IconCategoryExecution,
                TaskWorkflowStageKind.Review
                    or TaskWorkflowStageKind.Delivery
                    or TaskWorkflowStageKind.IssueCoordination => ThemeBrushes.IconCategoryGit,
                _ => ThemeBrushes.StatusNeutral,
            };
        }
    }

    public IBrush AgentRoleBrush
    {
        get
        {
            return Stage.Kind switch
            {
                TaskWorkflowStageKind.Validation => ThemeBrushes.IconCategoryAi,
                TaskWorkflowStageKind.Planning => ThemeBrushes.IconCategoryAi,
                TaskWorkflowStageKind.AcceptanceTest
                    or TaskWorkflowStageKind.Test
                    or TaskWorkflowStageKind.Implementation
                    or TaskWorkflowStageKind.Refactoring => ThemeBrushes.IconCategoryCode,
                TaskWorkflowStageKind.Review => ThemeBrushes.IconCategoryGit,
                TaskWorkflowStageKind.Verification
                    or TaskWorkflowStageKind.Delivery => ThemeBrushes.IconCategoryExecution,
                _ => ThemeBrushes.IconCategoryAi,
            };
        }
    }

    public IBrush Brush
    {
        get
        {
            return TaskWorkflowStatePresentation.Brush(DisplayState);
        }
    }

    private static AgentTokenUsage? AggregateTokenUsage(IReadOnlyList<TaskWorkflowAttempt> attempts)
    {
        long input = 0;
        long output = 0;
        long thinking = 0;
        long cached = 0;
        long total = 0;
        var hasAny = false;
        foreach (var attempt in attempts)
        {
            if (attempt.TokenUsage is not { } usage)
            {
                continue;
            }

            hasAny = true;
            input += usage.InputTokens ?? 0;
            output += usage.OutputTokens ?? 0;
            thinking += usage.ThinkingTokens ?? 0;
            cached += usage.CachedInputTokens ?? 0;
            total += usage.EffectiveTotal ?? 0;
        }

        return hasAny ? new(input, output, thinking, cached, total) : null;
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