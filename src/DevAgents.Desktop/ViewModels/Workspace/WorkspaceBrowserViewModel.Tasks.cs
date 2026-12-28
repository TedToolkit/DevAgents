// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Tasks.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json;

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
    private Dictionary<TaskIssueSelection, ObservedIssue> _issueSnapshots = [];

    private Dictionary<TaskIssueSelection, RequirementInventory> _requirementInventories = [];

    [ObservableProperty]
    public partial int SelectedProjectTab { get; set; }

    internal ChatContext? ProjectChatContext
    {
        get
        {
            return _workspace.State.Manifest is { } manifest
                && SelectedProject is { IsStartupPreview: false, Registration.Identity: { } project, }
                && manifest.Projects.FirstOrDefault(item => item.Identity == project) is { } registration
                    ? new(registration.ProjectStateId, project) : null;
        }
    }

    internal AggregateChatScope? AggregateChatContext
    {
        get
        {
            if (IsAtRoot)
            {
                return new();
            }

            if (SelectedEntry is not null || RootDirectory is null)
            {
                return null;
            }

            return SelectedGroup is { } group ? new(RootDirectory, group.Provider, group.Server,
                group.IsLocal ? "local" : group.NamespacePath) : new(RootDirectory);
        }
    }

    internal ChatContext? WorkspaceChatContext
    {
        get
        {
            return _workspace.State.Manifest is { Projects.Count: > 0, } manifest
                ? new(manifest.Projects[0].ProjectStateId, manifest.Projects[0].Identity) : null;
        }
    }

    internal IReadOnlyList<ProjectRegistration> OpenProjectRegistrations
    {
        get
        {
            return _workspace.State.Projects.Select(item => item.Registration).ToArray();
        }
    }

    internal Task RefreshTaskDataAsync()
    {
        return LoadTaskDataAsync();
    }

    internal bool IsRestoringTaskSelection { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPrepareIssues))]
    [NotifyPropertyChangedFor(nameof(PrepareButtonTooltip))]
    [NotifyPropertyChangedFor(nameof(PreparationSelectionText))]
    public partial IReadOnlyList<ObservedIssue> PreparationSelection { get; set; } = [];

    [ObservableProperty]
    public partial bool QueuePreparedTasks { get; set; }

    [ObservableProperty]
    public partial TaskPreparationGranularity PreparationGranularity { get; set; } = TaskPreparationGranularity.Auto;

    [SuppressMessage("Performance", "CA1822", Justification = "Bound by Avalonia XAML.")]
    public IReadOnlyList<string> PreparationGranularityOptions
    {
        get
        {
            return
            [
                Localization.Tasks.GranularityAuto,
                Localization.Tasks.GranularityOnePerIssue,
                Localization.Tasks.GranularityMergeIntoOne,
            ];
        }
    }

    [SuppressMessage("Performance", "CA1822", Justification = "Bound by Avalonia XAML.")]
    public IReadOnlyList<MenuChoice> PreparationGranularityChoices
    {
        get
        {
            return
            [
                new(Localization.Tasks.GranularityAuto, TaskPreparationGranularity.Auto),
                new(Localization.Tasks.GranularityOnePerIssue, TaskPreparationGranularity.OnePerIssue),
                new(Localization.Tasks.GranularityMergeIntoOne, TaskPreparationGranularity.MergeIntoOne),
            ];
        }
    }

    public int PreparationGranularityIndex
    {
        get
        {
            return (int)PreparationGranularity;
        }

        set
        {
            if (value is < 0 or > 2)
            {
                return;
            }

            PreparationGranularity = (TaskPreparationGranularity)value;
        }
    }

    private readonly ConcurrentDictionary<Guid, TaskCompletionSource> _pendingPreparationWaiters = [];

    private readonly HashSet<(Guid ProjectStateId, RepositoryIdentity Project)> _pendingWorkflowCatalogProjects = [];

    private DispatcherTimer? _workflowReloadTimer;

    private bool _pendingWorkflowProjectReload;

    [ObservableProperty]
    public partial string LiveWorkflowProgressText { get; set; } = "";

    private void OnTaskServiceWorkflowChanged(object? sender, TaskWorkflowChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var matchesSelected = SelectedTask?.Task.Id == args.TaskId
                && SelectedProject?.Registration.Identity == args.Project;

            if (args.Kind == TaskWorkflowChangeKind.LiveProgress)
            {
                if (matchesSelected)
                {
                    LiveWorkflowProgressText = args.ProgressMessage?.Trim() ?? "";
                }

                return;
            }

            if (matchesSelected)
            {
                LiveWorkflowProgressText = "";
            }

            if (SelectedProject?.Registration.Identity == args.Project)
            {
                _pendingWorkflowProjectReload = true;
                ScheduleCoalescedWorkflowReload();
            }
            else if (IsAggregateScope)
            {
                _pendingWorkflowCatalogProjects.Add((args.ProjectStateId, args.Project));
                ScheduleCoalescedWorkflowReload();
            }
        });
    }

    private void ScheduleCoalescedWorkflowReload()
    {
        if (_workflowReloadTimer is null)
        {
            _workflowReloadTimer = new() { Interval = TimeSpan.FromMilliseconds(150), };
            _workflowReloadTimer.Tick += OnWorkflowReloadTimerTick;
        }

        _workflowReloadTimer.Stop();
        _workflowReloadTimer.Start();
    }

    private void OnWorkflowReloadTimerTick(object? sender, EventArgs args)
    {
        _workflowReloadTimer?.Stop();
        var reloadProject = _pendingWorkflowProjectReload;
        var catalogTargets = _pendingWorkflowCatalogProjects.ToArray();
        _pendingWorkflowProjectReload = false;
        _pendingWorkflowCatalogProjects.Clear();
        if (reloadProject)
        {
            _backgroundScope.Run(_ => LoadTaskDataAsync());
        }

        foreach (var (projectStateId, project) in catalogTargets)
        {
            _backgroundScope.Run(ct => RefreshCatalogProjectTasksAsync(projectStateId, project, ct));
        }
    }

    [ObservableProperty]
    public partial IReadOnlyList<MenuChoice> PreparationChoices { get; set; } = [];

    public string PreparationSelectionText
    {
        get
        {
            return Localization.Issues.SelectionCount(PreparationSelection.Count.ToString(CultureInfo.CurrentCulture));
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPrepareIssues))]
    [NotifyPropertyChangedFor(nameof(PrepareButtonTooltip))]
    [NotifyPropertyChangedFor(nameof(CanEditTaskDefinition))]
    [NotifyPropertyChangedFor(nameof(TaskDefinitionEditDisabledReason))]
    [NotifyPropertyChangedFor(nameof(CanRetryPreparation))]
    public partial bool TaskBusy { get; set; }

    partial void OnTaskBusyChanged(bool value)
    {
        RefreshTaskControlAvailability();
    }

    [ObservableProperty]
    public partial string PreparationMessage { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LinkedTasks))]
    [NotifyPropertyChangedFor(nameof(IssueLinkedTasks))]
    [NotifyPropertyChangedFor(nameof(IssueLinkedTaskText))]
    [NotifyPropertyChangedFor(nameof(TaskDetailDependencies), nameof(HasTaskDetailDependencies))]
    public partial IReadOnlyList<TaskOverview> ProjectTasks { get; set; } = [];

    partial void OnProjectTasksChanged(IReadOnlyList<TaskOverview> value)
    {
        _projectDownstreamCounts = CountDownstreamTasks(value.Select(item => (SelectionKey(item), item.Task)));
        OnPropertyChanged(nameof(TaskDownstreamCounts));
        NotifyRelatedWorkChanged();
        RefreshTaskStatusSummary();
    }

    private IReadOnlyDictionary<TaskSelectionKey, int> _projectDownstreamCounts = new Dictionary<TaskSelectionKey, int>();

    private IReadOnlyDictionary<TaskSelectionKey, int> _aggregateDownstreamCounts = new Dictionary<TaskSelectionKey, int>();

    public IReadOnlyDictionary<TaskSelectionKey, int> TaskDownstreamCounts
    {
        get
        {
            return IsAggregateScope ? _aggregateDownstreamCounts : _projectDownstreamCounts;
        }
    }

    private static Dictionary<TaskSelectionKey, int> CountDownstreamTasks(IEnumerable<(TaskSelectionKey? Key, PreparedTask Task)> tasks)
    {
        var counts = new Dictionary<TaskSelectionKey, int>();
        foreach (var (key, task) in tasks)
        {
            if (key is null || task.LastControlAction == TaskControlAction.Cancel || task.IsDone)
            {
                continue;
            }

            foreach (var id in task.Current.Prerequisites.Select(item => item.TaskId).OfType<int>().Distinct())
            {
                var prerequisite = key with { TaskId = id, };
                counts[prerequisite] = counts.GetValueOrDefault(prerequisite) + 1;
            }
        }

        return counts;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTaskSearch))]
    [NotifyPropertyChangedFor(nameof(VisiblePreparationRequests))]
    public partial string TaskSearch { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TaskStatusFilterText))]
    [NotifyPropertyChangedFor(nameof(ShowArchiveFilterChip))]
    [NotifyPropertyChangedFor(nameof(ShowHideCancelledChip))]
    [NotifyPropertyChangedFor(nameof(HasTaskSearch))]
    public partial TaskDisplayStatus? TaskStatusFilter { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowArchiveFilterChip))]
    [NotifyPropertyChangedFor(nameof(TaskArchiveFilterText))]
    [NotifyPropertyChangedFor(nameof(HideCancelledTasks))]
    [NotifyPropertyChangedFor(nameof(ShowHideCancelledChip))]
    [NotifyPropertyChangedFor(nameof(HasTaskSearch))]
    public partial TaskArchiveFilter TaskArchiveFilter { get; set; } = TaskArchiveFilter.Active;

    public bool HideCancelledTasks
    {
        get
        {
            return TaskArchiveFilter == TaskArchiveFilter.Active;
        }

        set
        {
            TaskArchiveFilter = value ? TaskArchiveFilter.Active : TaskArchiveFilter.All;
        }
    }

    public bool ShowArchiveFilterChip
    {
        get
        {
            return TaskStatusFilter is null && TaskArchiveFilter != TaskArchiveFilter.All;
        }
    }

    public string TaskArchiveFilterText
    {
        get
        {
            return TaskArchiveFilter == TaskArchiveFilter.Archived
                ? Localization.Tasks.Archived
                : Localization.Tasks.AllActive;
        }
    }

    public bool ShowHideCancelledChip
    {
        get
        {
            return TaskStatusFilter is null && TaskArchiveFilter == TaskArchiveFilter.Active;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTaskSearch))]
    public partial string? TaskBranchFilter { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTaskSearch))]
    public partial string? TaskProjectFilter { get; set; }

    public IReadOnlyList<string> TaskProjectOptions
    {
        get
        {
            return AggregateTasks.Select(item => item.ProjectPath).Distinct(StringComparer.Ordinal)
                .Order(StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    [RelayCommand]
    private void FilterTaskProject(string? project)
    {
        TaskProjectFilter = project == TaskProjectFilter ? null : project;
    }

    partial void OnTaskProjectFilterChanged(string? value)
    {
        RefreshAggregateTaskFilter();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DependencyGraph))]
    public partial bool ShowTaskCanvas { get; set; }

    public bool HasTaskSearch
    {
        get
        {
            return !string.IsNullOrEmpty(TaskSearch) || TaskStatusFilter is not null
                || !string.IsNullOrEmpty(TaskBranchFilter) || !string.IsNullOrEmpty(TaskProjectFilter)
                || TaskArchiveFilter != TaskArchiveFilter.All;
        }
    }

    public IReadOnlyList<string> TaskBranchOptions
    {
        get
        {
            var tasks = IsAggregateScope ? AggregateTasks.Select(item => item.Task) : ProjectTasks.Select(item => item.Task);
            return tasks.Select(item => item.Current.TargetBranch).Where(branch => !string.IsNullOrWhiteSpace(branch))
                .Distinct(StringComparer.Ordinal).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    [RelayCommand]
    private void FilterTaskBranch(string? branch)
    {
        TaskBranchFilter = branch == TaskBranchFilter ? null : branch;
    }

    [RelayCommand]
    private void ShowTaskList()
    {
        ShowTaskCanvas = false;
    }

    [RelayCommand]
    private void ShowTaskDependencies()
    {
        ShowTaskCanvas = true;
    }

    partial void OnTaskBranchFilterChanged(string? value)
    {
        RefreshProjectTaskRows();
        RefreshAggregateTaskFilter();
    }

    public string TaskStatusFilterText
    {
        get
        {
            return TaskStatusFilter is { } status ? TaskStatusPresentation.Text(status) : "";
        }
    }

    private IReadOnlyList<TaskStatusChoice> _taskStatusSummary = [];

    private IReadOnlyList<TaskStatusChoice> _activeTaskStatusSummary = [];

    private IReadOnlyList<TaskStatusChoice> _archivedTaskStatusSummary = [];

    private TaskStatusChoice[] _taskStatusHighlights = [];

    private int _taskSummaryTotal;

    private int _taskArchivedTotal;

    private bool _resettingTaskFilters;

    public IReadOnlyList<TaskStatusChoice> TaskStatusSummary
    {
        get
        {
            return _taskStatusSummary;
        }
    }

    public IReadOnlyList<TaskStatusChoice> ActiveTaskStatusSummary
    {
        get
        {
            return _activeTaskStatusSummary;
        }
    }

    public IReadOnlyList<TaskStatusChoice> ArchivedTaskStatusSummary
    {
        get
        {
            return _archivedTaskStatusSummary;
        }
    }

    public IReadOnlyList<TaskStatusChoice> TaskStatusHighlights
    {
        get
        {
            return _taskStatusHighlights;
        }
    }

    public bool HasTaskStatusHighlights
    {
        get
        {
            return _taskStatusHighlights.Length > 0;
        }
    }

    public int TaskSummaryTotal
    {
        get
        {
            return _taskSummaryTotal;
        }
    }

    public int TaskArchivedTotal
    {
        get
        {
            return _taskArchivedTotal;
        }
    }

    public bool HasActiveTasks
    {
        get
        {
            return _taskSummaryTotal > 0;
        }
    }

    public bool HasArchivedTasks
    {
        get
        {
            return _taskArchivedTotal > 0;
        }
    }

    private static readonly TaskDisplayStatus[] _statusDisplayOrder =
    [
        TaskDisplayStatus.NeedsInput,
        TaskDisplayStatus.NeedsConfirmation,
        TaskDisplayStatus.Failed,
        TaskDisplayStatus.Blocked,
        TaskDisplayStatus.Delivering,
        TaskDisplayStatus.Running,
        TaskDisplayStatus.Queued,
        TaskDisplayStatus.Backlog,
        TaskDisplayStatus.Paused,
        TaskDisplayStatus.Done,
        TaskDisplayStatus.Cancelled,
    ];

    private void RefreshTaskStatusSummary()
    {
        var counts = new Dictionary<TaskDisplayStatus, int>();
        var activeTotal = 0;
        var archivedTotal = 0;
        if (IsAggregateScope)
        {
            if (AggregateTasks.Count > 0)
            {
                var projectGroups = AggregateTasks
                    .GroupBy(item => item.Selection.ProjectStateId)
                    .ToDictionary(group => group.Key, group => group.Select(item => item.Task).ToArray());
                foreach (var item in AggregateTasks)
                {
                    var siblings = projectGroups.GetValueOrDefault(item.Selection.ProjectStateId);
                    var status = item.IsRunning
                        ? TaskStatusPresentation.Resolve(item)
                        : TaskStatusPresentation.Resolve(item.Task, siblings);
                    counts[status] = counts.GetValueOrDefault(status) + 1;
                    if (TaskStatusPresentation.IsArchived(status))
                    {
                        archivedTotal++;
                    }
                    else
                    {
                        activeTotal++;
                    }
                }
            }
        }
        else
        {
            foreach (var item in ProjectTasks)
            {
                var status = TaskStatusPresentation.Resolve(item);
                counts[status] = counts.GetValueOrDefault(status) + 1;
                if (TaskStatusPresentation.IsArchived(status))
                {
                    archivedTotal++;
                }
                else
                {
                    activeTotal++;
                }
            }
        }

        var summary = new TaskStatusChoice[_statusDisplayOrder.Length];
        var activeSummary = new List<TaskStatusChoice>(8);
        var archivedSummary = new List<TaskStatusChoice>(2);
        var highlights = new List<TaskStatusChoice>(4);
        for (var i = 0; i < _statusDisplayOrder.Length; i++)
        {
            var status = _statusDisplayOrder[i];
            var choice = new TaskStatusChoice(status, counts.GetValueOrDefault(status));
            summary[i] = choice;
            if (TaskStatusPresentation.IsArchived(status))
            {
                archivedSummary.Add(choice);
            }
            else
            {
                activeSummary.Add(choice);
            }

            if (choice.Count > 0 && status is TaskDisplayStatus.NeedsInput or TaskDisplayStatus.NeedsConfirmation
                or TaskDisplayStatus.Failed or TaskDisplayStatus.Delivering or TaskDisplayStatus.Running)
            {
                highlights.Add(choice);
            }
        }

        var hadHighlights = _taskStatusHighlights.Length > 0;
        var previousActiveTotal = _taskSummaryTotal;
        var previousArchivedTotal = _taskArchivedTotal;
        _taskStatusSummary = summary;
        _activeTaskStatusSummary = activeSummary.ToArray();
        _archivedTaskStatusSummary = archivedSummary.ToArray();
        _taskStatusHighlights = highlights.ToArray();
        _taskSummaryTotal = activeTotal;
        _taskArchivedTotal = archivedTotal;
        OnPropertyChanged(nameof(TaskStatusSummary));
        OnPropertyChanged(nameof(ActiveTaskStatusSummary));
        OnPropertyChanged(nameof(ArchivedTaskStatusSummary));
        OnPropertyChanged(nameof(TaskStatusHighlights));
        if (hadHighlights != (_taskStatusHighlights.Length > 0))
        {
            OnPropertyChanged(nameof(HasTaskStatusHighlights));
        }

        if (previousActiveTotal != activeTotal)
        {
            OnPropertyChanged(nameof(TaskSummaryTotal));
            OnPropertyChanged(nameof(HasActiveTasks));
        }

        if (previousArchivedTotal == archivedTotal)
        {
            return;
        }

        OnPropertyChanged(nameof(TaskArchivedTotal));
        OnPropertyChanged(nameof(HasArchivedTasks));
    }

    [RelayCommand]
    internal void OpenTasksByStatus(TaskDisplayStatus status)
    {
        ResetIssueDetail();
        ResetTaskDetail();
        ShowApplicationHome();
        SelectedProjectTab = ProjectTabIndex.TASKS;
        _resettingTaskFilters = true;
        try
        {
            TaskSearch = "";
            TaskBranchFilter = null;
            TaskProjectFilter = null;
            TaskArchiveFilter = TaskArchiveFilter.Active;
            TaskStatusFilter = status;
        }
        finally
        {
            _resettingTaskFilters = false;
        }

        RefreshProjectTaskRows();
        RefreshAggregateTaskFilter();
    }

    [RelayCommand]
    internal void OpenActiveTasks()
    {
        ResetIssueDetail();
        ResetTaskDetail();
        ShowApplicationHome();
        SelectedProjectTab = ProjectTabIndex.TASKS;
        _resettingTaskFilters = true;
        try
        {
            TaskSearch = "";
            TaskBranchFilter = null;
            TaskProjectFilter = null;
            TaskStatusFilter = null;
            TaskArchiveFilter = TaskArchiveFilter.Active;
        }
        finally
        {
            _resettingTaskFilters = false;
        }

        RefreshProjectTaskRows();
        RefreshAggregateTaskFilter();
    }

    [RelayCommand]
    internal void OpenArchivedTasks()
    {
        ResetIssueDetail();
        ResetTaskDetail();
        ShowApplicationHome();
        SelectedProjectTab = ProjectTabIndex.TASKS;
        _resettingTaskFilters = true;
        try
        {
            TaskSearch = "";
            TaskBranchFilter = null;
            TaskProjectFilter = null;
            TaskStatusFilter = null;
            TaskArchiveFilter = TaskArchiveFilter.Archived;
        }
        finally
        {
            _resettingTaskFilters = false;
        }

        RefreshProjectTaskRows();
        RefreshAggregateTaskFilter();
    }

    [RelayCommand]
    private void FilterTaskStatus(TaskDisplayStatus? status)
    {
        TaskStatusFilter = status == TaskStatusFilter ? null : status;
    }

    [RelayCommand]
    private void ToggleHideCancelledTasks()
    {
        TaskArchiveFilter = TaskArchiveFilter == TaskArchiveFilter.Active ? TaskArchiveFilter.All : TaskArchiveFilter.Active;
    }

    [RelayCommand]
    private void ClearArchiveFilter()
    {
        TaskArchiveFilter = TaskArchiveFilter.All;
    }

    [RelayCommand]
    private void ShowAllTaskStatuses()
    {
        TaskStatusFilter = null;
        TaskArchiveFilter = TaskArchiveFilter.All;
    }

    [RelayCommand]
    private void ShowActiveTaskStatuses()
    {
        TaskStatusFilter = null;
        TaskArchiveFilter = TaskArchiveFilter.Active;
    }

    [RelayCommand]
    private void ShowArchivedTaskStatuses()
    {
        TaskStatusFilter = null;
        TaskArchiveFilter = TaskArchiveFilter.Archived;
    }

    partial void OnTaskArchiveFilterChanged(TaskArchiveFilter value)
    {
        RefreshProjectTaskRows();
        RefreshAggregateTaskFilter();
    }

    partial void OnTaskStatusFilterChanged(TaskDisplayStatus? value)
    {
        RefreshProjectTaskRows();
        RefreshAggregateTaskFilter();
    }

    partial void OnTaskSearchChanged(string value)
    {
        RefreshProjectTaskRows();
        RefreshAggregateTaskFilter();
    }

    [RelayCommand]
    private void ClearTaskSearch()
    {
        _resettingTaskFilters = true;
        try
        {
            TaskSearch = "";
            TaskStatusFilter = null;
            TaskBranchFilter = null;
            TaskProjectFilter = null;
            TaskArchiveFilter = TaskArchiveFilter.All;
        }
        finally
        {
            _resettingTaskFilters = false;
        }

        RefreshProjectTaskRows();
        RefreshAggregateTaskFilter();
    }

    private void RefreshProjectTaskRows()
    {
        if (IsAggregateScope || _resettingTaskFilters || _activeProjectPage is not { } page)
        {
            return;
        }

        var tasks = page.Tasks.Value?.Tasks ?? [];
        var requests = page.Tasks.Value?.Requests ?? [];
        var query = TaskSearch;
        WorkspaceNavigationBuilder.ReconcileByKey(page.VisibleTasks, tasks.Where(item =>
        {
            var status = TaskStatusPresentation.Resolve(item);
            return MatchesTaskStatusFilter(status) && MatchesTaskFilters(item.Task, status, "");
        }).ToArray(), item => (item.Task.Id, item.Task.PreviewNumber));
        WorkspaceNavigationBuilder.Reconcile(page.VisiblePreparations, string.IsNullOrWhiteSpace(query) ? requests
            : requests.Where(item => item.SourceLabel.Contains(query, StringComparison.OrdinalIgnoreCase)
                || PreparationStatusText(item.Request.Status).Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray());
        OnPropertyChanged(nameof(HasVisibleProjectTasks));
        if (ShowTaskCanvas)
        {
            OnPropertyChanged(nameof(DependencyGraph));
        }

        OnPropertyChanged(nameof(TaskBranchOptions));
        RefreshTaskControlAvailability();
    }

    public IReadOnlyList<TaskOverview> VisibleProjectTasks
    {
        get
        {
            return _activeProjectPage?.VisibleTasks ?? [];
        }
    }

    public bool HasVisibleProjectTasks
    {
        get
        {
            return VisibleProjectTasks.Count > 0;
        }
    }

    public TaskDependencyGraph DependencyGraph
    {
        get
        {
            if (!ShowTaskCanvas)
            {
                return TaskDependencyGraph.Empty;
            }

            if (IsAggregateScope)
            {
                var all = AggregateTasks.Select(item => new TaskGraphItem(item.Selection, item.Task, item.ProjectPath,
                    TaskStatusPresentation.Text(TaskStatusPresentation.Resolve(item.Task)), item.Open, item)).ToArray();
                return TaskDependencyGraph.Create(all, VisibleAggregateTasks.Select(item => item.Selection));
            }

            var projectTasks = ProjectTasks.Select(item => (Task: item, Key: SelectionKey(item)))
                .Where(item => item.Key is not null)
                .Select(item => new TaskGraphItem(item.Key!, item.Task.Task, "",
                    TaskStatusPresentation.Text(TaskStatusPresentation.Resolve(item.Task)),
                    new RelayCommand(() => OpenTaskDetail(item.Task)), item.Task)).ToArray();
            return TaskDependencyGraph.Create(projectTasks, VisibleProjectTasks.Select(SelectionKey).OfType<TaskSelectionKey>());
        }
    }

    private static bool MatchesTask(PreparedTask task, string query)
    {
        return task.Reference.Contains(query, StringComparison.OrdinalIgnoreCase)
            || task.DisplayReference.Contains(query, StringComparison.OrdinalIgnoreCase)
            || task.Current.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
            || task.Current.Objective.Contains(query, StringComparison.OrdinalIgnoreCase)
            || task.Current.TargetBranch.Contains(query, StringComparison.OrdinalIgnoreCase)
            || task.Current.Sources.Any(source => source.Definition is { } definition
                && $"#{definition.IssueId}".Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private bool MatchesTaskStatusFilter(TaskDisplayStatus status)
    {
        if (TaskStatusFilter is { } selected)
        {
            return status == selected;
        }

        return TaskArchiveFilter switch
        {
            TaskArchiveFilter.Active => !TaskStatusPresentation.IsArchived(status),
            TaskArchiveFilter.Archived => TaskStatusPresentation.IsArchived(status),
            _ => true,
        };
    }

    private bool MatchesTaskFilters(PreparedTask task, TaskDisplayStatus status, string projectPath)
    {
        return (TaskBranchFilter is null || task.Current.TargetBranch == TaskBranchFilter)
            && (string.IsNullOrWhiteSpace(TaskSearch) || MatchesTask(task, TaskSearch)
                || projectPath.Contains(TaskSearch, StringComparison.OrdinalIgnoreCase)
                || TaskStatusPresentation.Text(status).Contains(TaskSearch, StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<TaskPreparationItem> VisiblePreparationRequests
    {
        get
        {
            return _activeProjectPage?.VisiblePreparations ?? [];
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditTaskDefinition))]
    [NotifyPropertyChangedFor(nameof(TaskDefinitionEditDisabledReason))]
    [NotifyPropertyChangedFor(nameof(TaskPreparationHistory))]
    [NotifyPropertyChangedFor(nameof(TaskDetailReference))]
    [NotifyPropertyChangedFor(nameof(HasDefinitionHistory), nameof(IsViewingHistoricalDefinition))]
    [NotifyPropertyChangedFor(nameof(HasDeliveryEvidence), nameof(SelectedTaskDelivery), nameof(DeliveryTotalDurationText),
        nameof(DeliveryPhaseText), nameof(CanRefreshDeliveryStatus),
        nameof(CanRespondToWorkflowNeedsInput), nameof(WorkflowNeedsInputReason),
        nameof(WorkflowNeedsInputQuickOptions), nameof(HasWorkflowNeedsInputQuickOptions),
        nameof(CanSubmitWorkflowNeedsInput))]
    public partial TaskOverview? SelectedTask { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreparationDetail))]
    [NotifyPropertyChangedFor(nameof(CanRetryPreparation))]
    public partial TaskPreparationItem? SelectedPreparation { get; set; }

    public bool CanPrepareIssues
    {
        get
        {
            return _taskService is not null && !TaskBusy && IsScopeReadyForPrepare && PreparationSelection.Count > 0;
        }
    }

    public string? PrepareButtonTooltip
    {
        get
        {
            if (CanPrepareIssues)
            {
                return null;
            }

            if (_taskService is null)
            {
                return Localization.Tasks.PrepareUnavailable;
            }

            if (IsProjectLoading)
            {
                return Localization.Tasks.PrepareBusyLoading;
            }

            if (TaskBusy)
            {
                return Localization.Tasks.PrepareBusyAction;
            }

            if (!IsAggregateScope && !HasConnectedProject)
            {
                return Localization.Tasks.PrepareConnectProject;
            }

            return Localization.Tasks.PrepareSelectIssuesHint;
        }
    }

    public bool CanRetryPreparation
    {
        get
        {
            return _taskService is not null && !_switching && !TaskBusy
                && SelectedProject is { IsStartupPreview: false, Issues.State: IssueSyncState.Fresh, } project
                && SelectedPreparation?.Request is { } request
                && request.Status is PreparationStatus.NeedsInput or PreparationStatus.Failed or PreparationStatus.Interrupted
                && request.Sources.All(previous => project.Issues.Issues.Any(source =>
                    source.Issue.State == "open" && source.Issue.Id == previous.IssueId));
        }
    }

    public bool HasTaskPreparation
    {
        get
        {
            return _taskService is not null;
        }
    }

    public IReadOnlyList<TaskOverview> LinkedTasks
    {
        get
        {
            return ProjectTasks.Where(task => task.Task.Current.Sources.Any(source => source.Source.IssueId == SelectedIssue?.Issue.Id))
                .ToArray();
        }
    }

#pragma warning disable RCS1231 // Generated command signatures require value parameters.
    [RelayCommand]
    private Task PrepareCurrentActionAsync(CancellationToken cancellationToken)
    {
        return CanPrepareIssues ? PrepareSelectedAsync(QueuePreparedTasks, PreparationSelection, cancellationToken) : Task.CompletedTask;
    }

    [RelayCommand]
    private Task PrepareOnlyAsync(CancellationToken cancellationToken)
    {
        return PrepareSelectedAsync(false, PreparationSelection, cancellationToken);
    }

    [RelayCommand]
    private Task PrepareAndQueueAsync(CancellationToken cancellationToken)
    {
        return PrepareSelectedAsync(true, PreparationSelection, cancellationToken);
    }
#pragma warning restore RCS1231

    private async Task PrepareSelectedAsync(bool queue, IReadOnlyList<ObservedIssue> selected, CancellationToken cancellationToken)
    {
        if (_taskService is null || TaskBusy || selected.Count == 0)
        {
            return;
        }

        var selectedRoot = RootDirectory;
        var selectedProject = SelectedProject?.Registration;
        var aggregate = IsAggregateScope;
        if (!await FlushIssueAnnotationsAsync().ConfigureAwait(true))
        {
            SetPreparationMessage(Localization.Issues.AnnotationSaveFailed, DiagnosticSeverity.Error);
            return;
        }

        if (TaskBusy || !SameWorkspacePath(selectedRoot, RootDirectory) || selectedProject != SelectedProject?.Registration
            || aggregate != IsAggregateScope)
        {
            return;
        }

        if (!_taskService.IsPreview && selected.Any(item => !item.Issue.IsOpen))
        {
            SetPreparationMessage(Localization.Tasks.PrepareOpenIssues, DiagnosticSeverity.Warning);
            return;
        }

        selected = selected.Where(item => !IsIssuePreparing(item)).ToArray();
        if (selected.Count == 0)
        {
            return;
        }

        if (IsAggregateScope)
        {
            await PrepareAggregateIssuesAsync(queue, selected, cancellationToken).ConfigureAwait(true);
            return;
        }

        if (SelectedProject is not { } project)
        {
            return;
        }

        if (!_taskService.IsPreview && (project.Issues.State != IssueSyncState.Fresh
            || selected.Any(item => !project.Issues.Issues.Any(source =>
                source.Issue.Id == item.Issue.Id && source.Revision == item.Revision && source.Issue.IsOpen))))
        {
            SetPreparationMessage(Localization.Tasks.PrepareRefreshIssues, DiagnosticSeverity.Warning);
            return;
        }

        var root = RootDirectory;
        var page = _activeProjectPage;
        var authority = page?.AuthorityVersion;
        var selection = selected.Select(source => new TaskIssueSelection(source.Issue.Id, source.Revision)).ToArray();
        var waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var enqueuedId = _taskService.EnqueuePreparation(root, project.Registration.ProjectStateId,
            project.Registration.Identity, project.Registration.LastKnownFullName, selection, queue, PreparationGranularity);
        if (enqueuedId != Guid.Empty)
        {
            _pendingPreparationWaiters[enqueuedId] = waiter;
            if (!_taskService.PreparationQueue.Items.Any(item => item.RequestId == enqueuedId)
                && _pendingPreparationWaiters.TryRemove(enqueuedId, out _))
            {
                waiter.TrySetResult();
            }

            PreparationSelection = [];
            SetPreparationMessage(Localization.Tasks.PreparingMessage, DiagnosticSeverity.Info);
            _backgroundScope.Run(_ => ObserveSinglePreparationAsync(
                waiter.Task, page, authority, root, project.Registration, selection));
            return;
        }

        TaskBusy = true;
        SetPreparationMessage(Localization.Tasks.PreparingMessage, DiagnosticSeverity.Info);
        try
        {
            var results = await _taskService.PrepareGroupedAsync(project.Registration.Identity, selection, queue,
                PreparationGranularity, cancellationToken).ConfigureAwait(true);
            if (!IsCurrentProjectPage(page, authority, root, project.Registration))
            {
                return;
            }

            SetPreparationMessage(string.Join(Environment.NewLine, results.Select(PreparationSummary)),
                results.Select(item => PreparationSeverity(item.Status)).DefaultIfEmpty(DiagnosticSeverity.Info).Min());
            await LoadTaskDataAsync().ConfigureAwait(true);
            if (IsCurrentProjectPage(page, authority, root, project.Registration))
            {
                SelectedPreparation = PreparationRequests.FirstOrDefault(item => results.Any(result => result.Id == item.Request.Id));
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or OperationCanceledException or JsonException)
        {
            if (IsCurrentProjectPage(page, authority, root, project.Registration))
            {
                SetPreparationMessage(exception.Message, DiagnosticSeverity.Error);
            }
        }
        finally
        {
            TaskBusy = false;
            await RefreshOwningTaskContentAsync(page, authority).ConfigureAwait(true);
        }
    }

    private async Task ObserveSinglePreparationAsync(Task waitTask, ProjectPageViewModel? page, long? authority,
        string? root, ProjectRegistration registration, TaskIssueSelection[] selection)
    {
        try
        {
            await waitTask.ConfigureAwait(true);
            if (!IsCurrentProjectPage(page, authority, root, registration))
            {
                return;
            }

            await LoadTaskDataAsync().ConfigureAwait(true);
            while (IsCurrentProjectPage(page, authority, root, registration) && page!.Tasks.IsReading)
            {
                await LoadTaskDataAsync(reuse: true).ConfigureAwait(true);
            }

            if (IsCurrentProjectPage(page, authority, root, registration))
            {
                if (page!.Tasks.Value is { } currentData)
                {
                    ApplyTaskData(currentData);
                }

                var latest = PreparationRequests.FirstOrDefault(item => item.Request.Sources.ToHashSet().SetEquals(selection));
                if (latest is not null)
                {
                    SelectedPreparation = latest;
                }

                PreparationMessage = "";
            }
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation while observing background preparation.
        }
    }

    private async Task ObserveAggregatePreparationsAsync(IReadOnlyList<Task> waiters, IReadOnlyList<string> roots)
    {
        try
        {
            await Task.WhenAll(waiters).ConfigureAwait(true);
            foreach (var node in WorkspaceNodes.Where(node => roots.Any(root => SameWorkspacePath(root, node.Path))))
            {
                node.NextSynchronizationAt = null;
            }

            RequestCatalogRefresh();
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation while observing background preparations.
        }
    }

    private async Task PrepareAggregateIssuesAsync(bool queue, IReadOnlyList<ObservedIssue> selected,
        CancellationToken cancellationToken)
    {
        var scope = CurrentSettingsScope();
        var owners = selected.GroupBy(issue => _issueOwners.GetValueOrDefault(IssueIdentity(issue))).ToArray();
        if (_taskService is null || owners.Any(batch => batch.Key?.Entry.Project is null))
        {
            SetPreparationMessage(Localization.Tasks.PrepareRefreshIssues, DiagnosticSeverity.Warning);
            return;
        }

        var batches = owners.Select(batch => (Root: batch.Key!.Root.Path, batch.Key.Path,
            batch.Key.Registration, Issues: batch.Select(issue => issue.Reference).ToArray())).ToArray();
        var waiters = new List<Task>();
        foreach (var batch in batches)
        {
            var waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var id = _taskService.EnqueuePreparation(batch.Root, batch.Registration.ProjectStateId,
                batch.Registration.Identity, batch.Path, batch.Issues, queue, PreparationGranularity);
            if (id != Guid.Empty)
            {
                _pendingPreparationWaiters[id] = waiter;
                if (!_taskService.PreparationQueue.Items.Any(item => item.RequestId == id)
                    && _pendingPreparationWaiters.TryRemove(id, out _))
                {
                    waiter.TrySetResult();
                }

                waiters.Add(waiter.Task);
            }
        }

        if (waiters.Count > 0)
        {
            PreparationSelection = [];
            SetPreparationMessage(Localization.Tasks.PreparingMessage, DiagnosticSeverity.Info);
            _backgroundScope.Run(_ => ObserveAggregatePreparationsAsync(
                waiters, batches.Select(batch => batch.Root).Distinct().ToArray()));
            return;
        }

        TaskBusy = true;
        SetPreparationMessage(Localization.Tasks.PreparingMessage, DiagnosticSeverity.Info);
        var messages = new List<string>(batches.Length);
        var severity = DiagnosticSeverity.Info;
        try
        {
            foreach (var batch in batches)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var results = await _taskService.PrepareGroupedInWorkspaceAsync(batch.Root, batch.Registration.ProjectStateId,
                        batch.Registration.Identity, batch.Issues, queue, PreparationGranularity, cancellationToken)
                        .ConfigureAwait(true);
                    foreach (var result in results)
                    {
                        messages.Add($"{batch.Path}: {PreparationSummary(result)}");
                        severity = (DiagnosticSeverity)Math.Min((int)severity, (int)PreparationSeverity(result.Status));
                    }
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException
                    or ArgumentException or UnauthorizedAccessException or JsonException)
                {
                    messages.Add($"{batch.Path}: {exception.Message}");
                    severity = DiagnosticSeverity.Error;
                }

                if (CurrentSettingsScope() == scope)
                {
                    SetPreparationMessage(string.Join(Environment.NewLine, messages), severity);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Completed project preparations remain visible after cancellation.
        }
        finally
        {
            TaskBusy = false;
            foreach (var node in WorkspaceNodes.Where(node => batches.Any(batch => SameWorkspacePath(batch.Root, node.Path))))
            {
                node.NextSynchronizationAt = null;
            }

            RequestCatalogRefresh();
        }
    }

    private static string PreparationSummary(TaskPreparation result)
    {
        var summary = $"{result.EffectiveTarget} · {PreparationStatusText(result.Status)} · "
            + $"{result.TaskIds.Count} {Localization.Tasks.CountLabel}";
        return string.IsNullOrWhiteSpace(result.Diagnostic)
            ? summary
            : $"{summary} · {result.Diagnostic}";
    }

    private bool SamePresentationScope(string? root, ProjectRegistration registration)
    {
        return SameWorkspacePath(RootDirectory, root) && SelectedProject?.Registration is { } current
            && current.Identity == registration.Identity && current.ProjectStateId == registration.ProjectStateId
            && current.ConnectionId == registration.ConnectionId && current.ConnectionAccountId == registration.ConnectionAccountId;
    }

    private bool IsCurrentProjectPage(ProjectPageViewModel? page, long? authority, string? root, ProjectRegistration registration)
    {
        return page is not null && ReferenceEquals(_activeProjectPage, page) && page.AuthorityVersion == authority
            && SamePresentationScope(root, registration);
    }

    private async Task RefreshOwningTaskContentAsync(ProjectPageViewModel? page, long? authorityVersion)
    {
        if (page is null || page.AuthorityVersion != authorityVersion)
        {
            return;
        }

        if (!ReferenceEquals(_activeProjectPage, page))
        {
            page.Tasks.MarkStale();
            page.ManagedIssues.MarkStale();
            return;
        }

        await LoadTaskDataAsync().ConfigureAwait(true);
        if (!ReferenceEquals(_activeProjectPage, page) || page.AuthorityVersion != authorityVersion)
        {
            return;
        }

        await LoadManagedIssueDataAsync().ConfigureAwait(true);
    }

    private CancellationTokenSource? _taskPreloadCancellation;

    private long _taskPreloadGeneration;

    private void CancelTaskPreload()
    {
        _taskPreloadCancellation?.Cancel();
        _taskPreloadCancellation?.Dispose();
        _taskPreloadCancellation = null;
    }

    private void ScheduleWorkspaceTaskPreload()
    {
        if (_taskService is null || !IsOpen || _workspace.State.IsDiscovering)
        {
            CancelTaskPreload();
            return;
        }

        var generation = Interlocked.Read(ref _workspaceGeneration);
        if (_taskPreloadGeneration != generation || _taskPreloadCancellation is null)
        {
            CancelTaskPreload();
            _taskPreloadGeneration = generation;
            _taskPreloadCancellation = CancellationTokenSource.CreateLinkedTokenSource(_windowCancellation);
        }

        var token = _taskPreloadCancellation.Token;
        var entries = AllEntries
            .Where(entry => !ReferenceEquals(entry, SelectedEntry) && entry.Project is not null && entry.Content.Tasks.Value is null)
            .ToArray();
        if (entries.Length == 0)
        {
            return;
        }

        foreach (var entry in entries)
        {
            _backgroundScope.Run(_ => PreloadEntryTasksAsync(entry, token));
        }
    }

    private async Task PreloadEntryTasksAsync(WorkspaceProjectEntry entry, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested || entry.Project is not { } observation || RootDirectory is not { } root)
        {
            return;
        }

        var page = entry.Content;
        page.ContentObservationTime ??= observation.Issues.FinishedAt;
        var previous = page.Tasks.Value;
        await ReadProjectContentAsync(page, observation.Registration, page.Tasks, nameof(page.Tasks),
            () => BuildTaskDataAsync(root, observation.Registration, previous), true, ApplyTaskData, entry,
            requireOpenWorkspaceState: true, isBackgroundPreload: true).ConfigureAwait(true);
    }

    internal Task LoadTaskDataForTestsAsync(bool reuse = false)
    {
        return LoadTaskDataAsync(reuse);
    }

    private readonly HashSet<Guid> _sweptDeliveryProjects = [];

    private Task LoadTaskDataAsync(bool reuse = false)
    {
        if (_taskService is null || RootDirectory is not { } root || SelectedProject is not { } project
            || _activeProjectPage is not { } page)
        {
            ClearTaskData();
            return Task.CompletedTask;
        }

        if (_sweptDeliveryProjects.Add(project.Registration.ProjectStateId))
        {
            var registration = project.Registration;
            _backgroundScope.Run(async ct =>
            {
                var swept = await _taskService.SweepExpiredDeliveryArtifactsAsync(
                    root, registration.ProjectStateId, registration.Identity, ct).ConfigureAwait(true);
                if (swept <= 0 || !IsCurrentProjectPage(page, page.AuthorityVersion, root, registration))
                {
                    return;
                }

                await LoadTaskDataAsync().ConfigureAwait(true);
            });
        }

        var previous = page.Tasks.Value;
        return ReadProjectContentAsync(page, project.Registration, page.Tasks, nameof(page.Tasks),
            () => BuildTaskDataAsync(root, project.Registration, previous), reuse, ApplyTaskData,
            requireOpenWorkspaceState: false, isBackgroundPreload: false);
    }

    private async Task<ProjectPageViewModel.TaskData> BuildTaskDataAsync(string root, ProjectRegistration registration,
        ProjectPageViewModel.TaskData? previous)
    {
        var result = await _taskService!.ReadLocalInWorkspaceAsync(
            root, registration.ProjectStateId, registration.Identity, CancellationToken.None).ConfigureAwait(false);
        var snapshots = result.IssueSnapshots.ToDictionary(item => item.Reference);
        var inventories = result.Inventories.ToDictionary(item => item.Source);
        var requests = result.Preparations.Select(request => new TaskPreparationItem(request,
            string.Join(", ", request.Sources.Select(source => $"#{snapshots[source].Issue.Number}")))).ToArray();
        var stableTasks = RetainEquivalentRows(previous?.Tasks, result.Tasks, item => (item.Task.Id, item.Task.PreviewNumber),
            ProjectContentJsonContext.Default.TaskOverview, AreTaskOverviewsEquivalent);
        var stableRequests = RetainEquivalentRows(previous?.Requests, requests, item => item.Request.Id,
            ProjectContentJsonContext.Default.TaskPreparationItem);
        return new(stableTasks, stableRequests, snapshots, inventories);
    }

    private static bool AreTaskOverviewsEquivalent(TaskOverview old, TaskOverview current)
    {
        if (old.Status != current.Status
            || old.CanQueue != current.CanQueue
            || old.CanPause != current.CanPause
            || old.CanCancel != current.CanCancel
            || old.IsSample != current.IsSample
            || old.IsRunning != current.IsRunning
            || !string.Equals(old.Blocker, current.Blocker, StringComparison.Ordinal))
        {
            return false;
        }

        return AreTasksEquivalent(old.Task, current.Task);
    }

    private static bool AreTasksEquivalent(PreparedTask a, PreparedTask b)
    {
        if (a.Id != b.Id
            || a.PreviewNumber != b.PreviewNumber
            || a.QueueOrder != b.QueueOrder
            || a.LastControlAction != b.LastControlAction
            || a.IsDone != b.IsDone
            || a.IsArchived != b.IsArchived
            || a.Revisions.Count != b.Revisions.Count
            || (a.ControlHistory?.Count ?? 0) != (b.ControlHistory?.Count ?? 0)
            || a.Current.Revision != b.Current.Revision
            || !string.Equals(a.Current.Title, b.Current.Title, StringComparison.Ordinal)
            || !string.Equals(a.Current.TargetBranch, b.Current.TargetBranch, StringComparison.Ordinal)
            || (a.Current.ConfirmationItems?.Count ?? 0) != (b.Current.ConfirmationItems?.Count ?? 0)
            || !AreDeliveriesEquivalent(a.Delivery, b.Delivery))
        {
            return false;
        }

        var wra = a.WorkflowRevisions;
        var wrb = b.WorkflowRevisions;
        if ((wra?.Count ?? 0) != (wrb?.Count ?? 0))
        {
            return false;
        }

        if (wra is not { Count: > 0, })
        {
            return true;
        }

        var wa = wra[^1];
        var wb = wrb![^1];
        if (wa.Revision != wb.Revision
            || wa.DefinitionRevision != wb.DefinitionRevision
            || wa.Stages.Count != wb.Stages.Count
            || wa.Slices.Count != wb.Slices.Count)
        {
            return false;
        }

        for (var i = 0; i < wa.Stages.Count; i++)
        {
            if (!AreStagesEquivalent(wa.Stages[i], wb.Stages[i]))
            {
                return false;
            }
        }

        for (var i = 0; i < wa.Slices.Count; i++)
        {
            if (wa.Slices[i].Id != wb.Slices[i].Id || wa.Slices[i].Stages.Count != wb.Slices[i].Stages.Count)
            {
                return false;
            }

            for (var j = 0; j < wa.Slices[i].Stages.Count; j++)
            {
                if (!AreStagesEquivalent(wa.Slices[i].Stages[j], wb.Slices[i].Stages[j]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool AreDeliveriesEquivalent(TaskDeliveryRecord? a, TaskDeliveryRecord? b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        if (a is null || b is null)
        {
            return false;
        }

        return a.ApprovalRequestId == b.ApprovalRequestId
            && a.FeedbackImages?.Count == b.FeedbackImages?.Count
            && string.Equals(a.PendingFeedback, b.PendingFeedback, StringComparison.Ordinal)
            && a.Artifacts?.BundleId == b.Artifacts?.BundleId
            && a.PullRequestNumber == b.PullRequestNumber
            && a.IsDraft == b.IsDraft
            && string.Equals(a.State, b.State, StringComparison.Ordinal)
            && string.Equals(a.DeliveryPhase, b.DeliveryPhase, StringComparison.Ordinal)
            && string.Equals(a.StatusMessage, b.StatusMessage, StringComparison.Ordinal);
    }

    private static bool AreStagesEquivalent(TaskWorkflowStage a, TaskWorkflowStage b)
    {
        if (a.Id != b.Id || a.Kind != b.Kind || a.Attempts.Count != b.Attempts.Count)
        {
            return false;
        }

        if (a.Attempts.Count == 0)
        {
            return true;
        }

        var la = a.Attempts[^1];
        var lb = b.Attempts[^1];
        return la.Number == lb.Number
            && la.State == lb.State
            && la.FinishedAt == lb.FinishedAt
            && string.Equals(la.Summary, lb.Summary, StringComparison.Ordinal);
    }

    private void ApplyTaskData(ProjectPageViewModel.TaskData data)
    {
        _issueSnapshots = data.IssueSnapshots;
        _requirementInventories = data.Inventories;
        OnPropertyChanged(nameof(TaskDetailSources));
        OnPropertyChanged(nameof(TaskDetailAcceptance));
        var tasks = data.Tasks;
        if (_optimisticStartingTasks.Count > 0 && ProjectTasks.Count > 0)
        {
            tasks = tasks.Select(item =>
                SelectionKey(item) is { } key && _optimisticStartingTasks.Contains(key)
                && ProjectTasks.FirstOrDefault(existing => SelectionKey(existing) == key) is { } optimistic
                    ? optimistic
                    : item).ToArray();
        }

        if (ReferenceEquals(ProjectTasks, tasks) && ReferenceEquals(PreparationRequests, data.Requests))
        {
            return;
        }

        RestoreTaskSelection(tasks, data.Requests);
        OnPropertyChanged(nameof(PreparationDetail));
    }

    private void ClearTaskData()
    {
        _issueSnapshots = [];
        _requirementInventories = [];
        ProjectTasks = [];
        PreparationRequests = [];
        RefreshProjectTaskRows();
        if (_openingDirectTask)
        {
            return;
        }

        SelectedTask = null;
        SelectedPreparation = null;
        ResetTaskDetail();
    }

    partial void OnSelectedIssueChanged(ObservedIssue? value)
    {
        OnPropertyChanged(nameof(LinkedTasks));
    }

    internal static string TaskStatusText(PreparedTaskStatus status)
    {
        return status switch
        {
            PreparedTaskStatus.Backlog => Localization.Tasks.Backlog,
            PreparedTaskStatus.Ready => Localization.Tasks.Ready,
            PreparedTaskStatus.Paused => Localization.Tasks.Paused,
            PreparedTaskStatus.Cancelled => Localization.Tasks.Cancelled,
            _ => Localization.Tasks.Blocked,
        };
    }

    internal static string PreparationStatusText(PreparationStatus status)
    {
        return status switch
        {
            PreparationStatus.Preparing => Localization.Tasks.Preparing,
            PreparationStatus.Prepared => Localization.Tasks.Prepared,
            PreparationStatus.NeedsInput => Localization.Tasks.NeedsInput,
            PreparationStatus.Interrupted => Localization.Tasks.Interrupted,
            _ => Localization.Tasks.Failed,
        };
    }

    private static string CheckText(PreparationCheck check)
    {
        return check switch
        {
            PreparationCheck.SourceAuthority => Localization.Tasks.CheckSourceAuthority,
            PreparationCheck.TargetContext => Localization.Tasks.CheckTargetContext,
            PreparationCheck.Coverage => Localization.Tasks.CheckCoverage,
            PreparationCheck.UniqueIdentityAndIntent => Localization.Tasks.CheckUniqueIdentityAndIntent,
            PreparationCheck.PrerequisiteGraph => Localization.Tasks.CheckPrerequisiteGraph,
            PreparationCheck.AtomicAdmission => Localization.Tasks.CheckAtomicAdmission,
            PreparationCheck.AtomicPreparation => Localization.Tasks.CheckAtomicPreparation,
            PreparationCheck.StructuredPlannerResult => Localization.Tasks.CheckStructuredPlannerResult,
            PreparationCheck.ExistingCoverage => Localization.Tasks.CheckExistingCoverage,
            _ => check.ToString(),
        };
    }

    private static void AppendItems(StringBuilder text, IReadOnlyList<string> items)
    {
        foreach (var item in items)
        {
            text.AppendLine(CultureInfo.CurrentCulture, $"• {item}");
        }
    }
}