// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.TaskPreparation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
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
        nameof(HasActivePreparations), nameof(ShowPreparingStatusIndicator), nameof(PreparationQueueSummaryText),
        nameof(PreparingIssueIds))]
    public partial PreparationQueueSnapshot PreparationQueue { get; set; } = PreparationQueueSnapshot.Empty;

    public IReadOnlySet<long> PreparingIssueIds
    {
        get
        {
            return PreparationQueue.Items.SelectMany(item => item.Sources).Select(item => item.IssueId).ToHashSet();
        }
    }

    internal bool IsIssuePreparing(ObservedIssue issue)
    {
        return PreparingIssueIds.Contains(issue.Issue.Id);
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
                var pruned = PreparationSelection.Where(item => !IsIssuePreparing(item)).ToArray();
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
        var remaining = PreparationSelection.Where(item => IssueIdentity(item) != IssueIdentity(issue));
        PreparationSelection = isChecked && !IsIssuePreparing(issue)
            && VisibleIssues.Any(item => IssueIdentity(item) == IssueIdentity(issue))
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
            text.AppendLine(CultureInfo.CurrentCulture, $"{PreparationStatusText(request.Status)} · {selected.SourceLabel}")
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
                    text.AppendLine(CultureInfo.CurrentCulture, $"✓ {CheckText(check)}");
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
        PreparationChoices = [new(Localization.Tasks.PrepareAndQueue, true), new(Localization.Tasks.PrepareOnly, false),];
        OnPropertyChanged(nameof(PreparationSelectionText));
        OnPropertyChanged(nameof(PrepareButtonTooltip));
        OnPropertyChanged(nameof(ValidateTaskButtonTooltip));
        OnPropertyChanged(nameof(CreateManualTaskTooltip));
        OnPropertyChanged(nameof(TaskDefinitionEditDisabledReason));
        RefreshProjectTaskRows();
        OnPropertyChanged(nameof(TaskStatusFilterText));
        OnPropertyChanged(nameof(TaskArchiveFilterText));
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