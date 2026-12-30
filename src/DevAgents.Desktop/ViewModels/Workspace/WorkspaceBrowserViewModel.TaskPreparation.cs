// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.TaskPreparation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.Json;

using Avalonia.Collections;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreparingRunningCount), nameof(PreparingWaitingCount),
        nameof(HasActivePreparations), nameof(ShowPreparingStatusIndicator), nameof(PreparationQueueSummaryText))]
    public partial PreparationQueueSnapshot PreparationQueue { get; set; } = PreparationQueueSnapshot.Empty;

    public int PreparationDisplayVersion { get; private set; }

    public string SelectedSourceChangeText
    {
        get
        {
            return SourceChangeText(SelectedTask);
        }
    }

    internal string SourceChangeText(object? row)
    {
        return row switch
        {
            AggregateTaskItem aggregate => SourceChangeText(aggregate.Task, aggregate.Selection.ProjectStateId),
            TaskOverview overview => SourceChangeText(overview.Task, SelectedProject?.Registration.ProjectStateId),
            _ => "",
        };
    }

    private string SourceChangeText(PreparedTask task, Guid? projectStateId)
    {
        var project = IsAggregateScope
            ? _scopeProjects.FirstOrDefault(item => item.Registration.ProjectStateId == projectStateId)?.Observation
            : SelectedProject;
        if (project is null || task.Current.Sources.Count == 0)
        {
            return "";
        }

        var changed = project.Issues.Issues.Where(issue => task.Current.Sources.Any(source =>
            source.Source.IssueId == issue.Issue.Id && source.Source.Revision != issue.Revision))
            .Select(issue => $"#{issue.Issue.Number}").ToArray();
        return changed.Length == 0 ? "" : $"{Localization.Tasks.SourceChanged} · {string.Join(", ", changed)}";
    }

    internal (string Text, string? Detail, bool Disabled) PreparationFor(ObservedIssue issue)
    {
        if (IssueProject(issue)?.Registration is not { } registration)
        {
            return ("", null, false);
        }

        var source = issue.Reference;
        bool Matches(RepositoryIdentity? project, Guid? stateId, IReadOnlyList<TaskIssueSelection>? sources)
        {
            return project == registration.Identity && (stateId is null || stateId == registration.ProjectStateId)
                && sources?.Contains(source) == true;
        }

        if (PreparationQueue.Items.FirstOrDefault(item => Matches(item.Project, item.ProjectStateId, item.Sources)) is { } active)
        {
            var stage = active.Stage switch
            {
                PreparationStage.CheckingIssues => Localization.Tasks.PrepareChecking,
                PreparationStage.ReadingContext => Localization.Tasks.PrepareReading,
                PreparationStage.Generating => Localization.Tasks.PrepareGenerating,
                PreparationStage.Validating => Localization.Tasks.PrepareValidating,
                PreparationStage.Saving => Localization.Tasks.PrepareSaving,
                _ => Localization.Tasks.PrepareWaiting,
            };
            return (stage, Localization.Tasks.PreparingIssueDisabledHint, true);
        }

        var tasks = IsAggregateScope
            ? AggregateTasks.Where(item => item.Selection.ProjectStateId == registration.ProjectStateId).Select(item => item.Task)
            : ProjectTasks.Where(item => !item.IsSample).Select(item => item.Task);
        var linked = tasks.Where(task => task.RetainsIssueCoverage
            && task.Current.Sources.Any(item => item.Source.IssueId == source.IssueId)).ToArray();
        var references = string.Join(", ", linked.Where(task => task.Current.Sources.Any(item => item.Source == source))
            .Select(task => task.DisplayReference));
        var prepared = references.Length > 0;
        var recent = PreparationQueue.RecentOutcomes?.FirstOrDefault(item => Matches(item.Project, item.ProjectStateId, item.Sources));
        var saved = IsAggregateScope ? null : PreparationRequests.LastOrDefault(item => item.Request.Sources.Contains(source))?.Request;
        if (recent is not null && ((saved?.Attempts is [.., var last,] && last.StartedAt > recent.FinishedAt)
            || (saved?.Receipts is [.., var receipt,] && receipt.VerifiedAt > recent.FinishedAt)))
        {
            recent = null;
        }

        var result = recent?.SourceOutcomes?.FirstOrDefault(item => item.Source == source);
        if (recent is null && saved is not null)
        {
            result = PreparationSourceOutcome.From(saved, source);
        }

        var status = result?.Status ?? recent?.Status;
        if (status is PreparationStatus.Failed or PreparationStatus.Interrupted or PreparationStatus.NeedsInput)
        {
            var label = TaskStatusPresentation.Text(status.Value);
            var reason = result?.Diagnostic ?? recent?.Diagnostic;
            var title = prepared ? $"{label} · {references}" : label;
            var message = string.IsNullOrWhiteSpace(reason) ? title : $"{title} · {reason}";
            return (message, message, prepared);
        }

        if (prepared)
        {
            return (references, references, true);
        }

        return linked.Length > 0 ? (Localization.Tasks.SourceChanged, Localization.Tasks.SourceChanged, false) : ("", null, false);
    }

    private void RefreshPreparationDisplay()
    {
        PreparationDisplayVersion++;
        OnPropertyChanged(nameof(PreparationDisplayVersion));
        OnPropertyChanged(nameof(SelectedSourceChangeText));
        OnPropertyChanged(nameof(CanPrepareIssues));
        OnPropertyChanged(nameof(CanRetryPreparation));
    }

    partial void OnPreparationQueueChanged(PreparationQueueSnapshot value)
    {
        RefreshPreparationDisplay();
    }

    partial void OnPreparationRequestsChanged(IReadOnlyList<TaskPreparationItem> value)
    {
        RefreshPreparationDisplay();
    }

    public int PreparingRunningCount
    {
        get
        {
            return PreparationQueue.RunningCount;
        }
    }

    public int PreparingWaitingCount
    {
        get
        {
            return PreparationQueue.WaitingCount;
        }
    }

    public bool HasActivePreparations
    {
        get
        {
            return PreparationQueue.TotalCount > 0;
        }
    }

    public bool ShowPreparingStatusIndicator
    {
        get
        {
            return HasActivePreparations;
        }
    }

    public string PreparationQueueSummaryText
    {
        get
        {
            if (PreparationQueue.TotalCount == 0)
            {
                return "";
            }

            if (PreparationQueue.WaitingCount > 0)
            {
                return string.Format(CultureInfo.CurrentCulture,
                    CompositeFormat.Parse(Localization.Tasks.PreparingQueueFormat),
                    PreparationQueue.RunningCount, PreparationQueue.WaitingCount);
            }

            return string.Format(CultureInfo.CurrentCulture,
                CompositeFormat.Parse(Localization.Tasks.PreparingActiveFormat),
                PreparationQueue.RunningCount);
        }
    }

    private void OnTaskServicePreparationQueueChanged(object? sender, PreparationQueueChangedEventArgs args)
    {
        var activeIds = args.Snapshot.Items.Select(item => item.RequestId).ToHashSet();
        foreach (var id in _pendingPreparationWaiters.Keys.ToArray())
        {
            if (!activeIds.Contains(id) && _pendingPreparationWaiters.TryRemove(id, out var waiter))
            {
                waiter.TrySetResult();
            }
        }

        Dispatcher.UIThread.Post(() =>
        {
            var previousCount = PreparationQueue.TotalCount;
            PreparationQueue = args.Snapshot;
            if (PreparationSelection.Count > 0)
            {
                var pruned = PreparationSelection.Where(item => !PreparationFor(item).Disabled).ToArray();
                if (pruned.Length != PreparationSelection.Count)
                {
                    PreparationSelection = pruned;
                }
            }

            if (args.Snapshot.TotalCount >= previousCount)
            {
                return;
            }

            _backgroundScope.Run(_ => LoadTaskDataAsync());
            if (!IsAggregateScope)
            {
                return;
            }

            RequestCatalogRefresh();
        });
    }

#pragma warning disable RCS1231 // RelayCommand requires by-value parameter.
    [RelayCommand]
    private void CancelQueuedPreparation(Guid requestId)
#pragma warning restore RCS1231
    {
        _taskService?.CancelQueuedPreparation(requestId);
    }

    public void SetIssueChecked(ObservedIssue issue, bool isChecked)
    {
        var remaining = PreparationSelection.Where(item => ProjectRows.IssueIdentity(item) != ProjectRows.IssueIdentity(issue));
        PreparationSelection = isChecked && !PreparationFor(issue).Disabled
            && VisibleIssues.Any(item => ProjectRows.IssueIdentity(item) == ProjectRows.IssueIdentity(issue))
            ? remaining.Append(issue).ToArray() : remaining.ToArray();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisiblePreparationRequests))]
    [NotifyPropertyChangedFor(nameof(TaskPreparationHistory))]
    [NotifyPropertyChangedFor(nameof(IssuePreparationRequests))]
    [NotifyPropertyChangedFor(nameof(HasIssuePreparationRequests))]
    public partial IReadOnlyList<TaskPreparationItem> PreparationRequests { get; set; } = [];

    public string PreparationDetail
    {
        get
        {
            if (SelectedPreparation is not { } selected)
            {
                return "";
            }

            var text = new StringBuilder();
            var request = selected.Request;
            text.AppendLine(CultureInfo.CurrentCulture, $"{TaskStatusPresentation.Text(request.Status)} · {selected.SourceLabel}")
                .AppendLine(request.Diagnostic)
                .AppendLine(CultureInfo.CurrentCulture, $"Target: {request.EffectiveTarget} · {request.PlanningRevision}")
                .AppendLine().AppendLine(Localization.Tasks.AssessedByPlanner).AppendLine(request.Rationale)
                .AppendLine().AppendLine(Localization.Tasks.VerifiedByHarness);
            if (request.Receipts is not { Count: > 0, })
            {
                text.AppendLine(Localization.Tasks.NoReceipt);
            }

            foreach (var receipt in request.Receipts ?? [])
            {
                text.AppendLine(CultureInfo.CurrentCulture, $"{receipt.VerifiedAt:g} · {receipt.Id}");
                foreach (var check in receipt.Checks)
                {
                    text.AppendLine(CultureInfo.CurrentCulture, $"✓ {TaskStatusPresentation.Text(check)}");
                }

                foreach (var revision in receipt.TaskRevisions)
                {
                    var reference = ProjectTasks.FirstOrDefault(item => item.Task.Id == revision.TaskId)?.Task.Reference
                        ?? new ProjectObjectReference(ProjectObjectKind.Task, revision.TaskId).ToString();
                    text.AppendLine(CultureInfo.CurrentCulture, $"{reference} · r{revision.DefinitionRevision}");
                }

                text.AppendLine();
            }

            foreach (var attempt in request.Attempts)
            {
                text.AppendLine(CultureInfo.CurrentCulture, $"{attempt.StartedAt:g} · {attempt.Runtime} · {attempt.ModelId}")
                    .AppendLine(CultureInfo.CurrentCulture, $"Session: {attempt.SessionId} · Run: {attempt.RunId}");
                foreach (var target in attempt.Targets ?? [])
                {
                    text.AppendLine(CultureInfo.CurrentCulture, $"• {target.Branch} · {target.Revision}");
                }
            }

            foreach (var task in ProjectTasks.Where(item => request.TaskIds.Contains(item.Task.Id)))
            {
                text.AppendLine(CultureInfo.CurrentCulture, $"{task.Task.Reference} · {task.Task.Current.Title}");
            }

            foreach (var question in request.Questions)
            {
                var reference = request.Sources.First(source => source.IssueId == question.IssueId);
                var number = _issueSnapshots.GetValueOrDefault(reference)?.Issue.Number;
                text.AppendLine(CultureInfo.CurrentCulture, $"• #{number}: {question.Question}");
            }

            return text.ToString();
        }
    }

    [RelayCommand]
    private async Task RetryPreparationAsync(CancellationToken cancellationToken)
    {
        if (!CanRetryPreparation || SelectedPreparation?.Request is not { } request || SelectedProject is not { } project)
        {
            return;
        }

        var selected = project.Issues.Issues.Where(source => source.Issue.State == "open"
            && request.Sources.Any(previous => previous.IssueId == source.Issue.Id)).ToArray();
        await PrepareSelectedAsync(request.Queue, selected, cancellationToken).ConfigureAwait(true);
    }

    private void RefreshTaskLocalization()
    {
        RefreshPreparationDisplay();
        PreparationChoices = [new(Localization.Tasks.PrepareAndQueue, true), new(Localization.Tasks.PrepareOnly, false),];
        OnPropertyChanged(nameof(PreparationSelectionText));
        OnPropertyChanged(nameof(PrepareButtonTooltip));
        OnPropertyChanged(nameof(ValidateTaskButtonTooltip));
        OnPropertyChanged(nameof(CreateManualTaskTooltip));
        OnPropertyChanged(nameof(TaskDefinitionEditDisabledReason));
        RefreshProjectTaskRows();
        RefreshTaskStatusSummary();
        RefreshWorkflowPresentation();
        OnPropertyChanged(nameof(PreparationDetail));
    }

    private void RestoreTaskSelection(IReadOnlyList<TaskOverview> tasks, IReadOnlyList<TaskPreparationItem> requests)
    {
        var taskId = SelectedTask?.Task.Id ?? (IsTaskDetailOpen ? _openTaskId : null);
        var preparationId = SelectedPreparation?.Request.Id;
        IsRestoringTaskSelection = true;
        try
        {
            ProjectTasks = tasks;
            PreparationRequests = requests;
            SelectedTask = taskId is { } targetId ? ProjectTasks.FirstOrDefault(item => item.Task.Id == targetId) : null;
            SelectedPreparation = PreparationRequests.FirstOrDefault(item => item.Request.Id == preparationId);
            RefreshProjectTaskRows();
        }
        finally
        {
            IsRestoringTaskSelection = false;
            RefreshTaskControlAvailability();
        }

        if (SelectedTask is not null)
        {
            return;
        }

        ResetTaskDetail();
    }
}