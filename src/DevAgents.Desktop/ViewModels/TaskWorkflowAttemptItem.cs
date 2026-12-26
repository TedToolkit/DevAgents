// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowAttemptItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed class TaskWorkflowAttemptItem
{
    public TaskWorkflowAttemptItem(TaskWorkflowAttempt attempt)
    {
        State = FormatState(attempt.State);
        Brush = FormatStateBrush(attempt.State);
        ExecutorText = FormatExecutor(attempt);
        DurationText = TaskWorkflowDurationConverter.Format(TaskWorkflowDurationConverter.Recorded(attempt));
        HeaderText = string.IsNullOrEmpty(DurationText)
            ? $"#{attempt.Number} · {State}"
            : $"#{attempt.Number} · {State} · {DurationText}";
        TimeRangeText = FormatTimeRange(attempt);
        SummaryText = attempt.Summary?.Trim() ?? "";
        RevisionText = FormatMeaningfulRevision(attempt.CandidateRevision);
    }

    public string HeaderText { get; }

    public string State { get; }

    public IBrush Brush { get; }

    public string ExecutorText { get; }

    public string DurationText { get; }

    public string TimeRangeText { get; }

    public string SummaryText { get; }

    public bool HasSummary
    {
        get
        {
            return !string.IsNullOrEmpty(SummaryText);
        }
    }

    public string RevisionText { get; }

    public bool HasRevision
    {
        get
        {
            return !string.IsNullOrEmpty(RevisionText);
        }
    }

    internal static string FormatState(TaskWorkflowAttemptState? state)
    {
        return state switch
        {
            TaskWorkflowAttemptState.Running => Localization.Common.Running,
            TaskWorkflowAttemptState.Passed => Localization.Tasks.Passed,
            TaskWorkflowAttemptState.Failed => Localization.Tasks.Failed,
            TaskWorkflowAttemptState.Interrupted => Localization.Tasks.Interrupted,
            TaskWorkflowAttemptState.NeedsInput => Localization.Tasks.WaitingForHuman,
            _ => Localization.Tasks.NotStarted,
        };
    }

    internal static IBrush FormatStateBrush(TaskWorkflowAttemptState? state)
    {
        return state switch
        {
            TaskWorkflowAttemptState.Running => ThemeBrushes.StatusInfo,
            TaskWorkflowAttemptState.Passed => ThemeBrushes.StatusSuccess,
            TaskWorkflowAttemptState.Failed => ThemeBrushes.StatusDanger,
            TaskWorkflowAttemptState.NeedsInput => ThemeBrushes.StatusWarning,
            _ => ThemeBrushes.StatusNeutral,
        };
    }

    internal static string FormatExecutor(TaskWorkflowAttempt attempt)
    {
        if (attempt.Runtime is { } runtime)
        {
            return string.IsNullOrWhiteSpace(attempt.ModelId)
                ? runtime.ToString()
                : $"{runtime} · {attempt.ModelId}";
        }

        return attempt.Actor switch
        {
            TaskWorkflowActor.Harness => Localization.Tasks.StageActorHarness,
            _ => Localization.Tasks.StageActorAgent,
        };
    }

    internal static string FormatTimeRange(TaskWorkflowAttempt attempt)
    {
        var start = attempt.StartedAt.ToLocalTime().ToString("T", System.Globalization.CultureInfo.CurrentCulture);
        if (attempt.FinishedAt is not { } finished)
        {
            return start;
        }

        var end = finished.ToLocalTime().ToString("T", System.Globalization.CultureInfo.CurrentCulture);
        return $"{start} – {end}";
    }

    internal static string FormatMeaningfulRevision(string? revision)
    {
        if (string.IsNullOrWhiteSpace(revision))
        {
            return "";
        }

        var trimmed = revision.Trim();
        if (trimmed.Equals("manual-draft", StringComparison.OrdinalIgnoreCase))
        {
            return "";
        }

        return trimmed.Length == 40 && trimmed.All(Uri.IsHexDigit)
            ? trimmed[..8]
            : trimmed;
    }
}