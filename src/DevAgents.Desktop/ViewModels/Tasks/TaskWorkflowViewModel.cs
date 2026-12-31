// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class TaskWorkflowViewModel : ObservableObject, IDisposable
{
    private readonly Func<TaskOverview?> _getSelectedTask;

    private readonly Func<TaskDefinition?> _getViewedTaskDefinition;

    private readonly Func<bool> _getIsTaskDetailOpen;

    private DispatcherTimer? _workflowDurationTimer;

    public TaskWorkflowViewModel(
        Func<TaskOverview?> getSelectedTask,
        Func<TaskDefinition?> getViewedTaskDefinition,
        Func<bool> getIsTaskDetailOpen)
    {
        ArgumentNullException.ThrowIfNull(getSelectedTask);
        ArgumentNullException.ThrowIfNull(getViewedTaskDefinition);
        ArgumentNullException.ThrowIfNull(getIsTaskDetailOpen);

        _getSelectedTask = getSelectedTask;
        _getViewedTaskDefinition = getViewedTaskDefinition;
        _getIsTaskDetailOpen = getIsTaskDetailOpen;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWorkflowGroups))]
    public partial IReadOnlyList<TaskWorkflowGroup> WorkflowGroups { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWorkflowHistory))]
    public partial IReadOnlyList<TaskWorkflowRevision> WorkflowHistory { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveWorkflowProfile))]
    public partial TaskWorkflowRevision? ViewedWorkflow { get; set; }

    public TaskWorkflowProfile? ActiveWorkflowProfile
    {
        get
        {
            if (ViewedWorkflow is { } viewed)
            {
                return viewed.Profile;
            }

            return _getSelectedTask()?.Task.Current.Kind switch
            {
                "Documentation" => TaskWorkflowProfile.Documentation,
                "Research" or "Investigation" or "Audit" => TaskWorkflowProfile.Investigation,
                _ => _getSelectedTask() is not null ? TaskWorkflowProfile.CodeTdd : null,
            };
        }
    }

    public bool HasWorkflowHistory
    {
        get
        {
            return WorkflowHistory.Count > 1;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWaitingForReply))]
    public partial TaskWorkflowStageItem? SelectedWorkflowStage { get; set; }

    public bool IsWaitingForReply
    {
        get
        {
            var task = _getSelectedTask()?.Task;
            if (task is not { LastControlAction: TaskControlAction.Start, IsArchived: false, NeedsDeliveryInput: false, }
                || SelectedWorkflowStage?.Latest is not
                    { Actor: TaskWorkflowActor.Human, State: TaskWorkflowAttemptState.ChangesRequested, }
                || task.WorkflowRevisions is not { Count: > 0, } revisions || ViewedWorkflow != revisions[^1]
                || ViewedWorkflow.DefinitionRevision != task.Current.Revision)
            {
                return false;
            }

            return TaskStatusSnapshot.ResolveQueued(task) == TaskDisplayStatus.Queued;
        }
    }

    [ObservableProperty]
    public partial TaskWorkflowGroup? SelectedWorkflowGroup { get; set; }

    public bool HasWorkflowGroups
    {
        get
        {
            return WorkflowGroups.Count > 0;
        }
    }

    public void Dispose()
    {
        StopDurationTimer();
    }

    internal void RefreshPresentation()
    {
        var definition = _getViewedTaskDefinition();
        var history = _getSelectedTask()?.Task.WorkflowRevisions?.Where(item => item.DefinitionRevision == definition?.Revision).ToArray()
            ?? Array.Empty<TaskWorkflowRevision>();
        var previous = ViewedWorkflow;
        var wasLatest = previous is null || (WorkflowHistory.Count > 0 && ReferenceEquals(previous, WorkflowHistory[^1]));
        WorkflowHistory = history;
        var latest = history.Length > 0 ? history[^1] : null;
        ViewedWorkflow = wasLatest ? latest : history.FirstOrDefault(item => item.Revision == previous!.Revision) ?? latest;
        BuildWorkflowGroups(ViewedWorkflow);
        UpdateWorkflowDurationTimer(ViewedWorkflow);
    }

    internal void StopDurationTimer()
    {
        _workflowDurationTimer?.Stop();
    }

    [RelayCommand]
    private void ViewWorkflowRevision(TaskWorkflowRevision workflow)
    {
        if (!WorkflowHistory.Contains(workflow))
        {
            return;
        }

        ViewedWorkflow = workflow;
        BuildWorkflowGroups(workflow);
    }

    [RelayCommand]
    private void SelectWorkflowGroup(TaskWorkflowGroup group)
    {
        SelectedWorkflowStage = null;
        SelectedWorkflowGroup = group;
    }

    [RelayCommand]
    private void SelectWorkflowStage(TaskWorkflowStageItem stage)
    {
        SelectedWorkflowGroup = null;
        SelectedWorkflowStage = stage;
    }

    private void UpdateWorkflowDurationTimer(TaskWorkflowRevision? workflow)
    {
        var hasRunning = workflow?.Stages
            .Concat(workflow.Slices.SelectMany(slice => slice.Stages))
            .SelectMany(stage => stage.Attempts)
            .Any(attempt => attempt.State == TaskWorkflowAttemptState.Running && attempt.FinishedAt is null) == true;
        if (!hasRunning)
        {
            _workflowDurationTimer?.Stop();
            return;
        }

        if (_workflowDurationTimer is null)
        {
            _workflowDurationTimer = new() { Interval = TimeSpan.FromSeconds(1), };
            _workflowDurationTimer.Tick += (_, _) =>
            {
                if (!_getIsTaskDetailOpen() || ViewedWorkflow is null)
                {
                    StopDurationTimer();
                    return;
                }

                foreach (var group in WorkflowGroups)
                {
                    group.RefreshLiveDuration();
                }
            };
        }

        if (_workflowDurationTimer.IsEnabled)
        {
            return;
        }

        _workflowDurationTimer.Start();
    }

    private void BuildWorkflowGroups(TaskWorkflowRevision? workflow)
    {
        if (workflow is null)
        {
            WorkflowGroups = [];
            SelectedWorkflowStage = null;
            SelectedWorkflowGroup = null;
            return;
        }

        var groups = new List<TaskWorkflowGroup>();
        var before = workflow.Stages.TakeWhile(stage => stage.Kind is not
            (TaskWorkflowStageKind.Verification or TaskWorkflowStageKind.Review or TaskWorkflowStageKind.Delivery)).ToArray();
        if (before.Length > 0)
        {
            groups.Add(new(0, Localization.Tasks.PlanningStages, Localization.Tasks.PlanningStagesDescription,
                before.Select(stage => new TaskWorkflowStageItem(stage, profile: workflow.Profile)).ToArray()));
        }

        groups.AddRange(workflow.Slices.Select(slice =>
            new TaskWorkflowGroup(slice.Id, slice.Title, slice.Objective,
                slice.Stages.Select(stage => new TaskWorkflowStageItem(
                    stage, profile: slice.Profile ?? workflow.Profile, sliceContext: slice.Title)).ToArray())));

        var after = workflow.Stages.Skip(before.Length).ToArray();
        var verifyAndReview = after
            .Where(stage => stage.Kind is TaskWorkflowStageKind.Verification or TaskWorkflowStageKind.Review)
            .ToArray();
        if (verifyAndReview.Length > 0)
        {
            var upstreamStages = before.Concat(workflow.Slices.SelectMany(slice => slice.Stages)).ToArray();
            var upstreamRunning = upstreamStages.Any(stage =>
                stage.Attempts.Count > 0 && stage.Attempts[^1].State == TaskWorkflowAttemptState.Running);
            var latestUpstreamActivity = upstreamStages
                .SelectMany(stage => stage.Attempts)
                .Select(attempt => attempt.FinishedAt ?? attempt.StartedAt)
                .DefaultIfEmpty(DateTimeOffset.MinValue)
                .Max();

            groups.Add(new(-1, Localization.Tasks.VerificationAndReviewStages, Localization.Tasks.VerificationStagesDescription,
                verifyAndReview.Select(stage =>
                {
                    var latestDownstream = stage.Attempts.Count > 0
                        ? stage.Attempts[^1].FinishedAt ?? stage.Attempts[^1].StartedAt
                        : DateTimeOffset.MinValue;
                    var pendingRework = stage.Attempts.Count > 0
                        && stage.Attempts[^1].State is TaskWorkflowAttemptState.Failed
                            or TaskWorkflowAttemptState.Interrupted
                            or TaskWorkflowAttemptState.ChangesRequested
                        && (upstreamRunning || latestUpstreamActivity > latestDownstream);
                    return new TaskWorkflowStageItem(stage, pendingRework, workflow.Profile);
                }).ToArray()));
        }

        var selectedId = SelectedWorkflowStage?.Stage.Id;
        var selectedGroupId = SelectedWorkflowGroup?.Id;
        var collapsed = WorkflowGroups.Where(item => !item.IsExpanded).Select(item => item.Id).ToHashSet();
        foreach (var group in groups)
        {
            group.IsExpanded = !collapsed.Contains(group.Id);
        }

        WorkflowGroups = groups;
        SelectedWorkflowGroup = groups.FirstOrDefault(item => item.Id == selectedGroupId);
        var stages = groups.SelectMany(item => item.Stages).ToArray();
        SelectedWorkflowStage = SelectedWorkflowGroup is null
            ? stages.FirstOrDefault(item => item.Stage.Id == selectedId)
                ?? stages.FirstOrDefault(item => item.Stage.Attempts.Count > 0
                    && item.Stage.Attempts[^1].State == TaskWorkflowAttemptState.NeedsInput)
                ?? stages.FirstOrDefault()
            : null;
    }

    partial void OnSelectedWorkflowStageChanged(TaskWorkflowStageItem? oldValue, TaskWorkflowStageItem? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsSelected = false;
        }

        if (newValue is not null)
        {
            newValue.IsSelected = true;
        }
    }

    partial void OnSelectedWorkflowGroupChanged(TaskWorkflowGroup? oldValue, TaskWorkflowGroup? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsSelected = false;
        }

        if (newValue is not null)
        {
            newValue.IsSelected = true;
        }
    }
}