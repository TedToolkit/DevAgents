// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowAttemptItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Media;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class TaskWorkflowAttemptItem : ObservableObject
{
    public TaskWorkflowAttemptItem(TaskWorkflowAttempt attempt, int totalAttempts = 1)
    {
        Attempt = attempt;
        DisplayState = TaskWorkflowStatePresentation.Resolve(attempt.State);
        State = TaskWorkflowStatePresentation.Text(DisplayState);
        StatusIcon = TaskWorkflowStatePresentation.Icon(DisplayState);
        StatusTooltip = TaskWorkflowStatePresentation.Tooltip(DisplayState);
        Brush = TaskWorkflowStatePresentation.Brush(DisplayState);

        var running = attempt.State == TaskWorkflowAttemptState.Running;
        var harness = attempt.Actor == TaskWorkflowActor.Harness;
        IsAgentRunning = running && !harness;
        IsHarnessRunning = running && harness;
        IsAgent = !running && !harness;
        IsHarness = !running && harness;

        Runtime = attempt.Runtime ?? RuntimeKind.Codex;
        HasRuntime = attempt.Runtime is not null;
        ShowAttemptNumber = totalAttempts > 1;
        AttemptBadgeText = $"#{attempt.Number}";
        ExecutorText = FormatExecutor(attempt);
        ModelDisplayText = FormatModelOnly(attempt);
        HasModelDisplay = !string.IsNullOrEmpty(ModelDisplayText);

        DurationText = TaskWorkflowDurationConverter.Format(TaskWorkflowDurationConverter.Recorded(attempt));
        HeaderText = string.IsNullOrEmpty(DurationText)
            ? $"#{attempt.Number} · {State}"
            : $"#{attempt.Number} · {State} · {DurationText}";
        TimeRangeText = FormatTimeRange(attempt);
        SummaryText = attempt.Summary?.Trim() ?? "";
        RevisionText = FormatMeaningfulRevision(attempt.CandidateRevision);
        TokenText = FormatCompactTokens(attempt.TokenUsage);
        TokenTooltip = FormatTokenBreakdown(attempt.TokenUsage);
        MetaLine = BuildMetaLine();
        ActionEventCard = IsHarness
            ? BuildHarnessActionCard(attempt, totalAttempts > 1, TimeRangeText, RevisionText, DurationText)
            : null;
    }

    public TaskWorkflowAttempt Attempt { get; }

    public TaskWorkflowStageDisplayState DisplayState { get; }

    public string HeaderText { get; }

    public string State { get; }

    public MaterialIconKind StatusIcon { get; }

    public string StatusTooltip { get; }

    public IBrush Brush { get; }

    public bool IsAgent { get; }

    public bool IsHarness { get; }

    public bool IsAgentRunning { get; }

    public bool IsHarnessRunning { get; }

    public bool IsRunning
    {
        get
        {
            return IsAgentRunning || IsHarnessRunning;
        }
    }

    public RuntimeKind Runtime { get; }

    public bool HasRuntime { get; }

    public bool ShowAttemptNumber { get; }

    public string AttemptBadgeText { get; }

    public string ExecutorText { get; }

    public string ModelDisplayText { get; }

    public bool HasModelDisplay { get; }

    [ObservableProperty]
    public partial string DurationText { get; set; }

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

    public string TokenText { get; }

    public bool HasTokens
    {
        get
        {
            return !string.IsNullOrEmpty(TokenText);
        }
    }

    public string TokenTooltip { get; }

    public string MetaLine { get; }

    public ChatActionEventViewModel? ActionEventCard { get; }

    internal void RefreshLiveDuration()
    {
        if (!IsRunning)
        {
            return;
        }

        DurationText = TaskWorkflowDurationConverter.Format(TaskWorkflowDurationConverter.Recorded(Attempt));
    }

    private string BuildMetaLine()
    {
        var parts = new List<string>(5);
        if (ShowAttemptNumber)
        {
            parts.Add(AttemptBadgeText);
        }

        parts.Add(ExecutorText);
        if (!string.IsNullOrEmpty(DurationText))
        {
            parts.Add(DurationText);
        }

        if (!string.IsNullOrEmpty(RevisionText))
        {
            parts.Add(RevisionText);
        }

        if (!string.IsNullOrEmpty(TimeRangeText))
        {
            parts.Add(TimeRangeText);
        }

        return string.Join(" · ", parts);
    }

    private static ChatActionEventViewModel BuildHarnessActionCard(
        TaskWorkflowAttempt attempt, bool showAttemptPrefix, string timeRangeText, string revisionText, string durationText)
    {
        var kind = attempt.State switch
        {
            TaskWorkflowAttemptState.Passed => ChatEventKind.Success,
            TaskWorkflowAttemptState.Failed => ChatEventKind.Failure,
            TaskWorkflowAttemptState.NeedsInput
                or TaskWorkflowAttemptState.Interrupted
                or TaskWorkflowAttemptState.ChangesRequested => ChatEventKind.Warning,
            _ => ChatEventKind.Info,
        };
        var baseSummary = string.IsNullOrWhiteSpace(attempt.Summary)
            ? TaskWorkflowStatePresentation.Text(TaskWorkflowStatePresentation.Resolve(attempt.State))
            : FirstLine(attempt.Summary);
        var displaySummary = showAttemptPrefix ? $"#{attempt.Number} · {baseSummary}" : baseSummary;

        var details = new List<ChatActionEventDetail>();
        if (!string.IsNullOrWhiteSpace(attempt.Summary) && !string.Equals(attempt.Summary.Trim(), baseSummary, StringComparison.Ordinal))
        {
            details.Add(new("Details", attempt.Summary.Trim()));
        }

        if (!string.IsNullOrEmpty(durationText))
        {
            details.Add(new("Duration", durationText));
        }

        if (!string.IsNullOrEmpty(revisionText))
        {
            details.Add(new("Commit", revisionText));
        }

        foreach (var ev in attempt.Evidence)
        {
            var label = ev.Kind.ToString();
            if (!string.IsNullOrWhiteSpace(ev.Summary))
            {
                details.Add(new(label, ev.Summary.Trim()));
            }
        }

        var card = new ChatActionEvent(kind, displaySummary, Details: details.Count > 0 ? details : null);
        return new(Guid.NewGuid(), card, timeRangeText);
    }

    private static string FirstLine(string text)
    {
        var trimmed = text.Trim();
        var idx = trimmed.IndexOfAny(['\r', '\n',]);
        var line = idx >= 0 ? trimmed[..idx].Trim() : trimmed;
        return line.Length > 72 ? line[..69].TrimEnd() + "..." : line;
    }

    internal static string FormatState(TaskWorkflowAttemptState? state, bool isPendingUpstreamRework = false)
    {
        return TaskWorkflowStatePresentation.Text(TaskWorkflowStatePresentation.Resolve(state, isPendingUpstreamRework));
    }

    internal static IBrush FormatStateBrush(TaskWorkflowAttemptState? state, bool isPendingUpstreamRework = false)
    {
        return TaskWorkflowStatePresentation.Brush(TaskWorkflowStatePresentation.Resolve(state, isPendingUpstreamRework));
    }

    internal static string FormatModelOnly(TaskWorkflowAttempt attempt)
    {
        if (attempt.Runtime is null)
        {
            return attempt.Actor switch
            {
                TaskWorkflowActor.Harness => Localization.Tasks.StageActorHarness,
                _ => Localization.Tasks.StageActorAgent,
            };
        }

        var model = string.IsNullOrWhiteSpace(attempt.ModelId) ? null : attempt.ModelId.Trim();
        var effort = string.IsNullOrWhiteSpace(attempt.ReasoningEffort) ? null : attempt.ReasoningEffort.Trim();
        if (model is null)
        {
            return attempt.Runtime.Value.ToString();
        }

        return effort is null ? model : $"{model} · {effort}";
    }

    internal static string FormatExecutor(TaskWorkflowAttempt attempt)
    {
        if (attempt.Runtime is { } runtime)
        {
            var model = string.IsNullOrWhiteSpace(attempt.ModelId) ? null : attempt.ModelId.Trim();
            var effort = string.IsNullOrWhiteSpace(attempt.ReasoningEffort) ? null : attempt.ReasoningEffort.Trim();
            if (model is null)
            {
                return runtime.ToString();
            }

            return effort is null ? $"{runtime} · {model}" : $"{runtime} · {model} ({effort})";
        }

        return attempt.Actor switch
        {
            TaskWorkflowActor.Harness => Localization.Tasks.StageActorHarness,
            _ => Localization.Tasks.StageActorAgent,
        };
    }

    internal static string FormatTimeRange(TaskWorkflowAttempt attempt)
    {
        var start = attempt.StartedAt.ToLocalTime().ToString("T", CultureInfo.CurrentCulture);
        if (attempt.FinishedAt is not { } finished)
        {
            return start;
        }

        var end = finished.ToLocalTime().ToString("T", CultureInfo.CurrentCulture);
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

    internal static string FormatCompactTokens(AgentTokenUsage? usage)
    {
        if (usage?.EffectiveTotal is not { } total || total <= 0)
        {
            return "";
        }

        return total >= 1000
            ? string.Create(CultureInfo.InvariantCulture, $"{total / 1000.0:0.#}k")
            : string.Create(CultureInfo.InvariantCulture, $"{total}");
    }

    internal static string FormatTokenBreakdown(AgentTokenUsage? usage)
    {
        if (usage is null)
        {
            return "";
        }

        var parts = new List<string>(5);
        if (usage.InputTokens is { } input)
        {
            var cachedSuffix = usage.CachedInputTokens is { } cached and > 0
                ? string.Create(CultureInfo.InvariantCulture, $" ({cached:N0} cached)")
                : "";
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"Input: {input:N0}{cachedSuffix}"));
        }

        if (usage.OutputTokens is { } output)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"Output: {output:N0}"));
        }

        if (usage.ThinkingTokens is { } thinking and > 0)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"Thinking: {thinking:N0}"));
        }

        if (usage.EffectiveTotal is { } total)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"Total: {total:N0}"));
        }

        return string.Join(Environment.NewLine, parts);
    }
}