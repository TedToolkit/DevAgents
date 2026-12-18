using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;

using Avalonia.Controls;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeViewModel : ObservableObject
{
    private static readonly PrototypeWorkflowStep EmptyStep = new("", "", "Waiting", "Select a workflow stage.", "", []);

    private readonly PrototypeTask _emptyTask = new(0, "", "");

    private readonly PrototypeCodeReview _emptyReview = new("", "", "", "", "");

    private readonly PrototypeWorkflowGroup _emptyWorkflowGroup = new("", []);

    private readonly Stack<PrototypeLocation> _history = [];

    private readonly Stack<PrototypeLocation> _forwardHistory = [];

    private string _lastRequest = "";

    private bool _updatingFilters;

    public PrototypeViewModel()
    {
        SelectedWorkspace = Workspaces[0];
        foreach (var workspace in Workspaces)
        {
            workspace.Settings.PropertyChanged += (_, _) => OnPropertyChanged(nameof(ActiveAgents));
            workspace.Switch = new RelayCommand(() => SelectedWorkspace = workspace);
            workspace.Conversation.Add(new("DevAgents", "Select a project to focus its work, or ask for a workspace summary."));
        }

        foreach (var filter in StatusFilters)
        {
            filter.PropertyChanged += (_, _) =>
            {
                if (_updatingFilters)
                {
                    return;
                }

                RefreshTaskQuery();
            };
        }
    }

    public IReadOnlyList<PrototypeWorkspace> Workspaces { get; } =
        [new("Development", "C:/Workspaces/Development", PrototypeData.CreateGroups()),
            new("Research Lab", "C:/Workspaces/Research", PrototypeData.CreateLabGroups()),];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Groups), nameof(WorkspaceSettings), nameof(ActiveAgents))]
    public partial PrototypeWorkspace SelectedWorkspace { get; set; } = null!;

    public IReadOnlyList<PrototypeGroup> Groups
    {
        get
        {
            return SelectedWorkspace.Groups;
        }
    }

    public object[] NavigationRoots
    {
        get
        {
            return Groups.Cast<object>().ToArray();
        }
    }

    partial void OnSelectedWorkspaceChanged(PrototypeWorkspace value)
    {
        OnPropertyChanged(nameof(NavigationRoots));
        SelectedNavigation = value.Groups[0].AllProjects.First();
        OpenWorkspaceHome();
    }

    public IReadOnlyList<PrototypeStatusFilter> StatusFilters { get; } =
        [new("Backlog"), new("Ready"), new("Running"), new("Blocked"), new("Review"), new("Awaiting merge"),
            new("Paused"), new("Completed"), new("Failed"), new("Canceled"),];

    public IReadOnlyList<string> TaskTabs { get; } = ["Workflow", "Description", "Acceptance", "Delivery",];

    public event EventHandler? SettingsRequested;

    public event EventHandler? FocusChatRequested;

    public PrototypeSettingsViewModel? Settings { get; private set; }

    public bool CanGoBack
    {
        get
        {
            return _history.Count > 0;
        }
    }

    public string BackTooltip
    {
        get
        {
            if (!_history.TryPeek(out var location))
            {
                return "Back";
            }

            return location.Page switch
            {
                PrototypePage.Task => $"Back to task {location.Task?.Reference}",
                _ => "Back to tasks",
            };
        }
    }

    public bool CanGoForward
    {
        get
        {
            return _forwardHistory.Count > 0;
        }
    }

    public string ForwardTooltip
    {
        get
        {
            return _forwardHistory.TryPeek(out var location) && location.Task is { } task ? $"Forward to task {task.Reference}" : "Forward";
        }
    }

    public PrototypeWorkspaceSettings WorkspaceSettings
    {
        get
        {
            return SelectedWorkspace.Settings;
        }
    }

    [ObservableProperty]
    public partial object? SelectedNavigation { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScopeName), nameof(ScopeInfo), nameof(DisplayedTasks), nameof(ChatMessages), nameof(ChatTitle))]
    public partial PrototypeGroup SelectedGroup { get; set; } = null!;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScopeName), nameof(ScopeInfo), nameof(DisplayedTasks), nameof(ChatMessages), nameof(ChatTitle))]
    [NotifyPropertyChangedFor(nameof(ShowProjectTools), nameof(CanCreateTask), nameof(StatusSummary), nameof(TaskCount))]
    public partial bool GroupScope { get; set; }

    [ObservableProperty]
    public partial bool WorkspaceScope { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NavigationWidth))]
    public partial bool ShowNavigation { get; set; } = true;

    public GridLength NavigationWidth
    {
        get
        {
            return new(ShowNavigation ? 205 : 0);
        }
    }

    public IEnumerable<PrototypeProject> ScopeProjects
    {
        get
        {
            return (WorkspaceScope, GroupScope) switch
            {
                (true, _) => Groups.SelectMany(group => group.AllProjects),
                (_, true) => SelectedGroup.AllProjects,
                _ => [SelectedProject,],
            };
        }
    }

    public IReadOnlyList<PrototypeScopeChild> ScopeChildren
    {
        get
        {
            var children = (WorkspaceScope, GroupScope) switch
            {
                (true, _) => Groups.Cast<object>(),
                (_, true) => SelectedGroup.Children,
                _ => [],
            };
            return children.Select(child => child switch
            {
                PrototypeGroup group => new PrototypeScopeChild(group.Name,
                    group.AllProjects.Count() == 1 ? "1 project" : $"{group.AllProjects.Count()} projects", group.Icon,
                    new RelayCommand(() => OpenBreadcrumb(group))),
                PrototypeProject project => new PrototypeScopeChild(project.Name, $"{project.Tasks.Count} tasks",
                    Material.Icons.MaterialIconKind.SourceBranch,
                    new RelayCommand(() => OpenBreadcrumb(project))),
                _ => throw new InvalidOperationException("Unknown scope node."),
            }).ToArray();
        }
    }

    public bool HasScopeChildren
    {
        get
        {
            return ScopeChildren.Count > 0;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreateTask))]
    public partial PrototypeProject? TaskTargetProject { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayedTasks), nameof(ChatMessages), nameof(ChatTitle), nameof(TaskCount))]
    [NotifyPropertyChangedFor(nameof(ScopeName), nameof(ScopeInfo), nameof(StatusSummary))]
    [NotifyPropertyChangedFor(nameof(DependencyOptions), nameof(DependencyGraph))]
    public partial PrototypeProject SelectedProject { get; set; } = null!;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChatMessages), nameof(ChatTitle), nameof(ChatAction), nameof(TaskDetails), nameof(CanCreateTask))]
    [NotifyPropertyChangedFor(nameof(DependencyOptions), nameof(HeaderBreadcrumbs), nameof(DependencyLinks), nameof(HasDependencyLinks))]
    [NotifyPropertyChangedFor(nameof(ShowProjectPicker))]
    public partial PrototypeTask? SelectedTask { get; set; }

    public IReadOnlyList<PrototypeDependencyLink> DependencyLinks
    {
        get
        {
            return TaskDetails.Prerequisites.Select(reference => new PrototypeDependencyLink(reference, new RelayCommand(() =>
            {
                SelectedPrerequisite = reference;
                OpenDependency();
            }))).ToArray();
        }
    }

    public bool HasDependencyLinks
    {
        get
        {
            return TaskDetails.Prerequisites.Count > 0;
        }
    }

    public IReadOnlyList<PrototypeBreadcrumb> HeaderBreadcrumbs
    {
        get
        {
            if (WorkspaceScope && SelectedTask is null && SelectedReview is null)
            {
                return [];
            }

            var project = SelectedProject;
            var owner = GroupScope && SelectedTask is null && SelectedReview is null ? SelectedGroup
                : Groups.SelectMany(group => group.AllGroups).First(group => group.Projects.Contains(project));
            var ancestors = Groups.SelectMany(group => group.AllGroups).Where(group => group.Server == owner.Server
                && (group == owner || owner.NamespacePath.StartsWith(group.NamespacePath + '/', StringComparison.Ordinal)))
                .OrderBy(group => group.NamespacePath.Length);
            var crumbs = ancestors.Select(group => new PrototypeBreadcrumb(group.Name,
                new RelayCommand(() => OpenBreadcrumb(group)))).ToList();
            if (!GroupScope || SelectedTask is not null || SelectedReview is not null)
            {
                crumbs.Add(new(project.Name, new RelayCommand(() => OpenBreadcrumb(project))));
            }

            if (SelectedTask is { } task)
            {
                crumbs.Add(new(task.Reference, null));
            }
            else if (SelectedReview is { } review)
            {
                crumbs.Add(new(review.Reference, null));
            }

            return crumbs;
        }
    }

    [ObservableProperty]
    public partial PrototypeTask? TaskListSelection { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReviewDetails), nameof(ChatMessages), nameof(ChatTitle))]
    [NotifyPropertyChangedFor(nameof(HeaderBreadcrumbs), nameof(CanCreateTask), nameof(ShowProjectPicker))]
    public partial PrototypeCodeReview? SelectedReview { get; set; }

    public PrototypeCodeReview ReviewDetails
    {
        get
        {
            return SelectedReview ?? _emptyReview;
        }
    }

    [ObservableProperty]
    public partial PrototypeCodeReview? ReviewListSelection { get; set; }

    public IEnumerable<PrototypeCodeReview> ScopeReviews
    {
        get
        {
            return ScopeProjects.SelectMany(project => project.Reviews);
        }
    }

    [ObservableProperty]
    public partial PrototypeTask? SuggestedDependency { get; set; }

    [ObservableProperty]
    public partial string? SelectedPrerequisite { get; set; }

    public IEnumerable<PrototypeTask> DependencyOptions
    {
        get
        {
            return SelectedProject.Tasks.Where(task => task != SelectedTask);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayedTasks), nameof(DependencyGraph), nameof(TaskCountSummary))]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayedTasks), nameof(IssueHeader), nameof(TaskHeader))]
    [NotifyPropertyChangedFor(nameof(StatusHeader), nameof(DependencyHeader))]
    public partial string SortColumn { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayedTasks), nameof(IssueHeader), nameof(TaskHeader))]
    [NotifyPropertyChangedFor(nameof(StatusHeader), nameof(DependencyHeader))]
    public partial bool SortDescending { get; set; }

    public string FilterSummary
    {
        get
        {
            var selected = StatusFilters.Where(filter => filter.IsSelected).ToArray();
            return selected.Length switch
            {
                0 => "No statuses",
                1 => selected[0].Name,
                _ => selected.Length == StatusFilters.Count ? "All statuses" : $"{selected.Length} statuses",
            };
        }
    }

    public bool HasStatusFilter
    {
        get
        {
            return StatusFilters.Any(filter => !filter.IsSelected);
        }
    }

    public string IssueHeader
    {
        get
        {
            return SortLabel("Issue");
        }
    }

    public string TaskHeader
    {
        get
        {
            return SortLabel("Task");
        }
    }

    public string StatusHeader
    {
        get
        {
            return SortLabel("Status");
        }
    }

    public string DependencyHeader
    {
        get
        {
            return SortLabel("Depends on");
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTaskList), nameof(ShowDependencyGraph), nameof(DependencyGraph))]
    public partial string TaskView { get; set; } = "List";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GraphZoomLabel))]
    public partial double GraphZoom { get; set; } = 1;

    [ObservableProperty]
    public partial double GraphOffsetX { get; set; }

    [ObservableProperty]
    public partial double GraphOffsetY { get; set; }

    public string GraphZoomLabel
    {
        get
        {
            return GraphZoom.ToString("P0", CultureInfo.InvariantCulture);
        }
    }

    public bool ShowDependencyGraph
    {
        get
        {
            return TaskView == "Canvas";
        }
    }

    public bool ShowTaskList
    {
        get
        {
            return !ShowDependencyGraph;
        }
    }

    public PrototypeDependencyGraph DependencyGraph
    {
        get
        {
            var visible = SelectedProject.Tasks.Where(MatchesTask).ToHashSet();
            var pending = new Stack<PrototypeTask>(visible);
            while (pending.TryPop(out var task))
            {
                foreach (var prerequisite in SelectedProject.Tasks.Where(item => task.Prerequisites.Any(reference =>
                    reference.StartsWith(item.Reference + " ·", StringComparison.Ordinal))))
                {
                    if (visible.Add(prerequisite))
                    {
                        pending.Push(prerequisite);
                    }
                }
            }

            return PrototypeDependencyGraph.Create(SelectedProject.Tasks.Where(visible.Contains).ToArray(), task =>
            {
                RememberLocation();
                SelectedTask = task;
            });
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkflowOverview), nameof(WorkflowAgentsSummary))]
    public partial IReadOnlyList<PrototypeWorkflowStep> Workflow { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<PrototypeWorkflowGroup> WorkflowGroups { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowStageDetails), nameof(ShowGroupDetails), nameof(GroupDetails))]
    public partial PrototypeWorkflowGroup? SelectedWorkflowGroup { get; set; }

    public PrototypeWorkflowGroup GroupDetails
    {
        get
        {
            return SelectedWorkflowGroup ?? _emptyWorkflowGroup;
        }
    }

    public bool ShowStageDetails
    {
        get
        {
            return SelectedWorkflowGroup is null;
        }
    }

    public bool ShowGroupDetails
    {
        get
        {
            return SelectedWorkflowGroup is not null;
        }
    }

    partial void OnSelectedWorkflowGroupChanged(PrototypeWorkflowGroup? value)
    {
        foreach (var group in WorkflowGroups)
        {
            group.IsSelected = ReferenceEquals(group, value);
        }

        if (value is null)
        {
            return;
        }

        SelectedStep = null;
    }

    public string WorkflowAgentsSummary
    {
        get
        {
            var assigned = Workflow.Where(step => step.AgentId.Length > 0).ToArray();
            var used = assigned.Where(step => step.State is not ("Waiting" or "Blocked" or "Skipped"))
                .Select(step => step.AgentId).Distinct().Count();
            var total = assigned.Select(step => step.AgentId).Distinct().Count();
            return $"{used} agents used · {total} assigned · {EffectiveAllocation()}";
        }
    }

    public string WorkflowOverview
    {
        get
        {
            var slices = Workflow.Select(step => step.Slice).Where(slice => slice > 0).Distinct().Count();
            return slices > 0 ? $"{slices} slices · {Workflow.Count} stages" : $"{Workflow.Count} stages";
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkflowDetails))]
    public partial PrototypeWorkflowStep? SelectedStep { get; set; }

    partial void OnSelectedStepChanged(PrototypeWorkflowStep? value)
    {
        if (value is not null)
        {
            SelectedWorkflowGroup = null;
        }

        foreach (var card in WorkflowGroups.SelectMany(group => group.Cards))
        {
            card.IsSelected = ReferenceEquals(card.Step, value);
        }
    }

    [ObservableProperty]
    public partial string ChatInput { get; set; } = "";

    [ObservableProperty]
    public partial bool IsVoiceInputActive { get; set; }

    [ObservableProperty]
    public partial string Notice { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowWorkflow), nameof(ShowDescription), nameof(ShowAcceptance), nameof(ShowDelivery))]
    public partial string TaskTab { get; set; } = "Workflow";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTasks), nameof(ShowTask), nameof(ShowReviews), nameof(ShowReview))]
    public partial PrototypePage Page { get; set; }

    public PrototypeTask TaskDetails
    {
        get
        {
            return SelectedTask ?? _emptyTask;
        }
    }

    public PrototypeWorkflowStep WorkflowDetails
    {
        get
        {
            return SelectedStep ?? EmptyStep;
        }
    }

    public string ScopeName
    {
        get
        {
            return (WorkspaceScope, GroupScope) switch
            {
                (true, _) => SelectedWorkspace.Name,
                (_, true) => SelectedGroup.Name,
                _ => SelectedProject.Name,
            };
        }
    }

    public string ScopeInfo
    {
        get
        {
            return ShowProjectTools ? SelectedProject.Branch : $"{ScopeProjects.Count()} projects";
        }
    }

    public bool ShowProjectTools
    {
        get
        {
            return !GroupScope && !WorkspaceScope;
        }
    }

    public bool ShowProjectPicker
    {
        get
        {
            return !ShowProjectTools && SelectedTask is null && SelectedReview is null;
        }
    }

    public bool CanCreateTask
    {
        get
        {
            return ShowProjectTools || SelectedTask is not null || SelectedReview is not null || TaskTargetProject is not null;
        }
    }

    private IEnumerable<PrototypeTask> ScopeTasks
    {
        get
        {
            return ScopeProjects.SelectMany(project => project.Tasks);
        }
    }

    public IEnumerable<PrototypeTask> DisplayedTasks
    {
        get
        {
            var tasks = ScopeTasks.Where(MatchesTask);
            var sorted = SortColumn switch
            {
                "Issue" => tasks.OrderBy(task => task.Number),
                "Task" => tasks.OrderBy(task => task.Title, StringComparer.OrdinalIgnoreCase),
                "Status" => tasks.OrderBy(task => task.State, StringComparer.OrdinalIgnoreCase),
                "Depends on" => tasks.OrderBy(task => task.Dependency, StringComparer.OrdinalIgnoreCase),
                _ => null,
            };
            if (sorted is null)
            {
                return tasks;
            }

            return SortDescending ? sorted.Reverse() : sorted;
        }
    }

    private bool MatchesTask(PrototypeTask task)
    {
        if (!StatusFilters.Any(filter => filter.IsSelected && filter.Name == task.State))
        {
            return false;
        }

        var query = SearchText?.Trim() ?? "";
        return query.Length == 0 || task.Reference.Contains(query, StringComparison.OrdinalIgnoreCase)
            || task.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
            || task.ProjectName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || task.Agent.Contains(query, StringComparison.OrdinalIgnoreCase)
            || task.Description.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    public string TaskCountSummary
    {
        get
        {
            var visible = DisplayedTasks.Count();
            return visible == TaskCount ? $"{TaskCount} tasks" : $"{visible} of {TaskCount} tasks";
        }
    }

    public int TaskCount
    {
        get
        {
            return ScopeTasks.Count();
        }
    }

    public string StatusSummary
    {
        get
        {
            return $"{ScopeTasks.Count(task => task.State == "Ready")} ready  ·  "
                   + $"{ScopeTasks.Count(task => task.State == "Running")} running  ·  "
                   + $"{ScopeTasks.Count(task => task.State == "Blocked")} blocked  ·  "
                   + $"{ScopeTasks.Count(task => task.State == "Review")} in review  ·  "
                   + $"{ScopeTasks.Count(task => task.State == "Awaiting merge")} awaiting merge  ·  "
                   + $"{ScopeTasks.Count(task => task.State == "Backlog")} backlog  ·  "
                   + $"{ScopeTasks.Count(task => task.State == "Paused")} paused  ·  "
                   + $"{ScopeTasks.Count(task => task.State == "Completed")} completed  ·  "
                   + $"{ScopeTasks.Count(task => task.State == "Failed")} failed  ·  "
                   + $"{ScopeTasks.Count(task => task.State == "Canceled")} canceled";
        }
    }

    public string ActiveAgents
    {
        get
        {
            var active = Groups.SelectMany(group => group.AllProjects).SelectMany(project => project.Tasks)
                .Count(task => task.State == "Running");
            return $"Agents: {active}/{WorkspaceSettings.MaxAgents}";
        }
    }

    public IReadOnlyList<PrototypeActiveAgent> ActiveAgentRows
    {
        get
        {
            return Groups.SelectMany(group => group.AllProjects).SelectMany(project => project.Tasks)
                .Where(task => task.State == "Running")
                .Select(task => new PrototypeActiveAgent(task, new RelayCommand(() => OpenActiveTask(task)))).ToArray();
        }
    }

    public bool HasActiveAgents
    {
        get
        {
            return ActiveAgentRows.Count > 0;
        }
    }

    public IReadOnlyList<PrototypeStatusSummaryItem> StatusItems
    {
        get
        {
            return ScopeTasks.GroupBy(task => task.State).Select(group =>
                new PrototypeStatusSummaryItem($"{group.Count()} {group.Key}", group.Key,
                    new RelayCommand(() => OpenStatusTasks(group.Key)))).ToArray();
        }
    }

    public ObservableCollection<PrototypeMessage> ChatMessages
    {
        get
        {
            var scope = (WorkspaceScope, GroupScope) switch
            {
                (true, _) => SelectedWorkspace.Conversation,
                (_, true) => SelectedGroup.Conversation,
                _ => SelectedProject.Conversation,
            };
            return SelectedTask?.Conversation ?? SelectedReview?.Conversation ?? scope;
        }
    }

    public string ChatTitle
    {
        get
        {
            return (SelectedTask, SelectedReview) switch
            {
                ({ } task, _) => $"Task {task.Reference} conversation",
                (_, { } review) => $"{review.Reference} review",
                _ => $"{ScopeName} chat",
            };
        }
    }

    public string ChatAction
    {
        get
        {
            return SelectedTask switch
            {
                null => "Draft issue",
                { State: "Completed" or "Canceled", } => "Follow-up",
                _ => "Blocking follow-up",
            };
        }
    }

    public bool ShowTasks
    {
        get
        {
            return Page == PrototypePage.Tasks;
        }
    }

    public bool ShowTask
    {
        get
        {
            return Page == PrototypePage.Task;
        }
    }

    public bool ShowReviews
    {
        get
        {
            return Page == PrototypePage.Reviews;
        }
    }

    public bool ShowReview
    {
        get
        {
            return Page == PrototypePage.Review;
        }
    }

    public bool ShowWorkflow
    {
        get
        {
            return TaskTab == "Workflow";
        }
    }

    public bool ShowDescription
    {
        get
        {
            return TaskTab == "Description";
        }
    }

    public bool ShowAcceptance
    {
        get
        {
            return TaskTab == "Acceptance";
        }
    }

    public bool ShowDelivery
    {
        get
        {
            return TaskTab == "Delivery";
        }
    }

    partial void OnSelectedProjectChanged(PrototypeProject value)
    {
        Notice = "";
    }

    partial void OnSelectedNavigationChanged(object? value)
    {
        switch (value)
        {
            case PrototypeGroup group:
                WorkspaceScope = false;
                SelectedGroup = group;
                GroupScope = true;
                SelectedProject = group.AllProjects.FirstOrDefault() ?? SelectedProject;
                break;
            case PrototypeProject project:
                WorkspaceScope = false;
                SelectedGroup = Groups.SelectMany(group => group.AllGroups).First(group => group.Projects.Contains(project));
                GroupScope = false;
                SelectedProject = project;
                break;
            default:
                return;
        }

        TaskTargetProject = null;
        OpenTasks();
        RefreshScope();
    }

    [RelayCommand]
    private void OpenWorkspaceHome()
    {
        WorkspaceScope = true;
        GroupScope = false;
        SelectedNavigation = null;
        TaskTargetProject = null;
        OpenTasks();
        RefreshScope();
    }

    [RelayCommand]
    private void ToggleNavigation()
    {
        ShowNavigation = !ShowNavigation;
    }

    partial void OnSelectedTaskChanged(PrototypeTask? value)
    {
        _lastRequest = "";
        ChatInput = "";
        SuggestedDependency = null;
        SelectedPrerequisite = value?.Prerequisites.FirstOrDefault();
        if (value is not null)
        {
            SelectedReview = null;
            SelectedProject = Groups.SelectMany(group => group.AllProjects).First(project => project.Remote == value.ProjectRemote);
            Page = PrototypePage.Task;
            TaskTab = value.State == "Backlog" ? "Description" : "Workflow";
            RefreshWorkflow();
        }
        else
        {
            Workflow = [];
            WorkflowGroups = [];
            SelectedWorkflowGroup = null;
            SelectedStep = null;
        }
    }

    partial void OnSelectedTaskChanged(PrototypeTask? oldValue, PrototypeTask? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnTaskSettingsChanged;
        }

        if (newValue is not null)
        {
            newValue.PropertyChanged += OnTaskSettingsChanged;
        }
    }

    private void OnTaskSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PrototypeTask.AgentAllocation))
        {
            return;
        }

        RefreshAllocationPreview();
    }

    partial void OnTaskListSelectionChanged(PrototypeTask? value)
    {
        if (value is not null && value != SelectedTask)
        {
            RememberLocation();
            SelectedTask = value;
        }
    }

    partial void OnReviewListSelectionChanged(PrototypeCodeReview? value)
    {
        if (value is null || value == SelectedReview)
        {
            return;
        }

        RememberLocation();
        SelectedReview = value;
    }

    partial void OnSelectedReviewChanged(PrototypeCodeReview? value)
    {
        if (value is null)
        {
            return;
        }

        SelectedTask = null;
        SelectedProject = Groups.SelectMany(group => group.AllProjects).First(project => project.Remote == value.ProjectRemote);
        Page = PrototypePage.Review;
    }

    [RelayCommand]
    private void OpenTasks()
    {
        _history.Clear();
        _forwardHistory.Clear();
        NotifyNavigation();
        TaskListSelection = null;
        SelectedTask = null;
        SelectedReview = null;
        ReviewListSelection = null;
        Page = PrototypePage.Tasks;
        ResetTaskFilters();
        TaskView = "List";
        ResetGraphZoom();
        _lastRequest = "";
        ChatInput = "";
        IsVoiceInputActive = false;
    }

    [RelayCommand]
    private void OpenReviews()
    {
        RememberLocation();
        SelectedTask = null;
        SelectedReview = null;
        ReviewListSelection = null;
        Page = PrototypePage.Reviews;
        OnPropertyChanged(nameof(ScopeReviews));
    }

    [RelayCommand]
    private void ReviewCandidate()
    {
        if (SelectedReview is not { } review)
        {
            return;
        }

        review.State = "Review ready";
        review.Summary = "Sample review: focused checks require stronger regression evidence before integration.";
        review.Findings.Clear();
        review.Findings.Add(new("Blocking", "Regression coverage", "Add a focused test for the reported boundary condition."));
        review.Findings.Add(new("Observation", "Architecture consistency", "Document the intended ownership of the new behavior."));
        const string message = "Review ready. I found one blocking regression coverage gap and one architecture observation.";
        if (SelectedProject.ReviewPublication.Mode == "Automatic")
        {
            review.State = "Review published";
            review.Conversation.Add(new("Reviewer", message + " Prototype: published the review."));
            return;
        }

        var approve = new RelayCommand(() =>
        {
            review.State = "Review published";
            review.Conversation.Add(new("DevAgents", "Prototype: approved and published the native review."));
        });
        review.Conversation.Add(new("Reviewer", message, "Approve review", SelectedProject.ReviewPublication.IsAvailable ? approve : null));
    }

    [RelayCommand]
    private void GoBack()
    {
        if (!_history.TryPop(out var location))
        {
            return;
        }

        _forwardHistory.Push(CaptureLocation());
        RestoreLocation(location);
        NotifyNavigation();
    }

    [RelayCommand]
    private void GoForward()
    {
        if (!_forwardHistory.TryPop(out var location))
        {
            return;
        }

        _history.Push(CaptureLocation());
        RestoreLocation(location);
        NotifyNavigation();
    }

    private void OpenBreadcrumb(object node)
    {
        if (!ReferenceEquals(SelectedNavigation, node))
        {
            SelectedNavigation = node;
            return;
        }

        RememberLocation();
        TaskListSelection = null;
        SelectedTask = null;
        Page = PrototypePage.Tasks;
        ResetTaskFilters();
        TaskView = "List";
    }

    private void OpenActiveTask(PrototypeTask task)
    {
        var project = Groups.SelectMany(group => group.AllProjects).First(item => item.Remote == task.ProjectRemote);
        if (!ReferenceEquals(SelectedNavigation, project))
        {
            SelectedNavigation = project;
        }

        RememberLocation();
        SelectedTask = task;
    }

    private void OpenStatusTasks(string status)
    {
        RememberLocation();
        TaskListSelection = null;
        SelectedTask = null;
        SelectedReview = null;
        Page = PrototypePage.Tasks;
        SearchText = "";
        SetStatusSelection([status,]);
        TaskView = "List";
    }

    [RelayCommand]
    private void ResetGraphZoom()
    {
        GraphZoom = 1;
        GraphOffsetX = 0;
        GraphOffsetY = 0;
    }

    [RelayCommand]
    private void SelectTaskView(string view)
    {
        TaskView = view;
    }

    [RelayCommand]
    private void SortTasks(string column)
    {
        if (SortColumn == column)
        {
            SortDescending = !SortDescending;
            return;
        }

        SortColumn = column;
        SortDescending = false;
    }

    private string SortLabel(string column)
    {
        return SortColumn == column ? column + (SortDescending ? " ↓" : " ↑") : column;
    }

    [RelayCommand]
    private void SelectAllStatuses()
    {
        SetStatusSelection(StatusFilters.Select(filter => filter.Name));
    }

    [RelayCommand]
    private void ClearStatuses()
    {
        SetStatusSelection([]);
    }

    private void SetStatusSelection(IEnumerable<string> names)
    {
        var selected = names.ToHashSet(StringComparer.Ordinal);
        _updatingFilters = true;
        try
        {
            foreach (var filter in StatusFilters)
            {
                filter.IsSelected = selected.Contains(filter.Name);
            }
        }
        finally
        {
            _updatingFilters = false;
        }

        RefreshTaskQuery();
    }

    private void ResetTaskFilters()
    {
        SelectAllStatuses();
        SearchText = "";
        SortColumn = "";
        SortDescending = false;
    }

    private void RefreshTaskQuery()
    {
        OnPropertyChanged(nameof(FilterSummary));
        OnPropertyChanged(nameof(HasStatusFilter));
        OnPropertyChanged(nameof(DisplayedTasks));
        OnPropertyChanged(nameof(TaskCountSummary));
        OnPropertyChanged(nameof(DependencyGraph));
    }

    [RelayCommand]
    private void OpenWorkspaceRules()
    {
        RequestSettings(new PrototypeSettingsViewModel("Workspace settings", SelectedWorkspace.Name,
            SelectedWorkspace.Folder + "/devagents.workspace.json", SelectedProject, false, WorkspaceSettings, true));
    }

    [RelayCommand]
    private void OpenGroupRules()
    {
        RequestSettings(new PrototypeSettingsViewModel("Group overview", SelectedGroup.Tooltip,
            "Native repository namespace", SelectedProject, false, WorkspaceSettings, GroupProjects: SelectedGroup.AllProjects.ToArray()));
    }

    [RelayCommand]
    private void OpenSettings()
    {
        RequestSettings(new PrototypeSettingsViewModel("Project settings", SelectedProject.Remote,
            "Operational settings · Repository documents", SelectedProject, true, WorkspaceSettings));
    }

    [RelayCommand]
    private void SendMessage()
    {
        var request = ChatInput.Trim();
        if (request.Length == 0)
        {
            return;
        }

        _lastRequest = request;
        ChatMessages.Add(new PrototypeMessage("You", request));
        if (SelectedTask is null)
        {
            ChatMessages.Add(new PrototypeMessage("Planner",
                "I can turn this request into a scoped task with explicit acceptance criteria."));
            ChatMessages.Add(new PrototypeMessage("Discovery agent",
                "I would check existing issues for related work before adding a new task."));
        }
        else
        {
            ChatMessages.Add(new PrototypeMessage("Developer", "I have recorded your feedback for the next implementation attempt."));
            ChatMessages.Add(new PrototypeMessage("Reviewer",
                "I can reassess the candidate after the follow-up and verification are complete."));
        }

        ChatInput = "";
        IsVoiceInputActive = false;
    }

    [RelayCommand]
    private void ToggleVoiceInput()
    {
        IsVoiceInputActive = !IsVoiceInputActive;
        Notice = IsVoiceInputActive ? "Prototype voice input preview. No microphone capture is started." : "Voice input preview stopped.";
    }

    [RelayCommand]
    private void CreateFromChat()
    {
        if (!CanCreateTask)
        {
            Notice = "Choose the owning project for this task.";
            return;
        }

        var original = SelectedTask;
        var objective = string.IsNullOrWhiteSpace(ChatInput) ? _lastRequest : ChatInput.Trim();
        if (string.IsNullOrWhiteSpace(objective))
        {
            Notice = "Describe the issue request or follow-up in chat first.";
            FocusChatRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        var project = !ShowProjectTools && original is null && SelectedReview is null && TaskTargetProject is { } target
            ? target : SelectedProject;
        var conversation = ChatMessages;
        var title = original is null ? objective.Split('\n')[0] : $"Follow up on {original.Reference}";
        var enroll = original is not null || objective.Contains("task", StringComparison.OrdinalIgnoreCase)
                     || objective.Contains("implement", StringComparison.OrdinalIgnoreCase);
        var proposal = PrepareIssue(project, title.Length > 72 ? title[..72] : title, objective, enroll);
        if (original is { State: not ("Completed" or "Canceled" or "Backlog" or "Paused" or "Failed"), })
        {
            original.State = "Blocked";
        }

        ChatInput = "";
        AddProposal(project, proposal, conversation, false, original);
        RefreshScope();
        if (original is null)
        {
            return;
        }

        RefreshWorkflow();
    }

    private void AddProposal(PrototypeProject project, PrototypeIssueProposal proposal, ObservableCollection<PrototypeMessage> conversation,
        bool queueAfterPublication, PrototypeTask? original = null)
    {
        var metadata = $"Label: {proposal.Label} · Milestone: {proposal.Milestone} · Assignee: {proposal.Assignee}";
        var message = $"Issue proposal · {proposal.Title}\n{proposal.Description}\n{metadata}";
        if (project.IssuePublication.Mode == "Disabled")
        {
            conversation.Add(new PrototypeMessage("Issue Author", message + "\nPublication is disabled by project policy."));
            return;
        }

        if (project.IssuePublication.Mode == "Automatic")
        {
            conversation.Add(new PrototypeMessage("Issue Author", message));
            PublishIssue(project, proposal, conversation, queueAfterPublication, original);
            return;
        }

        RelayCommand? approve = null;
        approve = new(() =>
        {
            PublishIssue(project, proposal, conversation, queueAfterPublication, original);
            approve?.NotifyCanExecuteChanged();
        }, () => !proposal.Published);
        conversation.Add(new PrototypeMessage("Issue Author", message, "Approve issue", approve));
    }

    private void PublishIssue(PrototypeProject project, PrototypeIssueProposal proposal,
        ObservableCollection<PrototypeMessage> conversation,
        bool queue, PrototypeTask? original)
    {
        if (proposal.Published)
        {
            return;
        }

        if (!project.IssuePublication.IsAvailable)
        {
            conversation.Add(new("DevAgents", "Issue publication is currently disabled by project policy."));
            return;
        }

        proposal.Published = true;
        var number = Math.Max(project.PublishedIssueNumber, project.Tasks.Select(task => task.Number).DefaultIfEmpty().Max()) + 1;
        project.PublishedIssueNumber = number;
        var enrolled = (project.TaskLabel.Length == 0 || project.TaskLabel == proposal.Label)
                       && (project.TaskMilestone.Length == 0 || project.TaskMilestone == proposal.Milestone)
                       && (project.TaskAssignee.Length == 0 || project.TaskAssignee == proposal.Assignee);
        if (enrolled)
        {
            var task = new PrototypeTask(number, proposal.Title, proposal.Description)
            {
                ProjectName = project.Name, ProjectRemote = project.Remote, IssueAuthor = "Agent proposal",
                IssueLabel = proposal.Label, IssueMilestone = proposal.Milestone, IssueAssignee = proposal.Assignee,
                State = queue || (project.AutoQueueLabel.Length > 0 && proposal.Label == project.AutoQueueLabel) ? "Ready" : "Backlog",
            };
            project.Tasks.Add(task);
            if (original is { State: not ("Completed" or "Canceled"), })
            {
                var link = $"{task.Reference} · Agent follow-up";
                original.Dependency = original.Dependency == "None" ? link : $"{original.Dependency}\n{link}";
            }
        }

        var result = enrolled ? "Enrolled as a managed Task." : "Issue only; it does not match task enrollment rules.";
        conversation.Add(new PrototypeMessage("DevAgents", $"Prototype: published #{number} in {project.Name}. {result}"));
        RefreshScope();
    }

    [RelayCommand]
    private void QueueTask()
    {
        if (SelectedTask is not { } task || !task.CanQueue)
        {
            return;
        }

        task.State = task.Dependency == "None" ? "Ready" : "Blocked";
        Notice = "Prototype: the task is queued and will start when its prerequisites and project policy allow it.";
        RefreshScope();
        RefreshWorkflow();
    }

    [RelayCommand]
    private void PauseTask()
    {
        if (SelectedTask is not { } task || !task.CanPause)
        {
            return;
        }

        if (task.State is "Running" or "Review")
        {
            task.PriorWorkflowSteps = Workflow.Where(step => step.State != "Waiting")
                .Select(step => step.State == "Running" ? step with { State = "Paused" } : step).ToArray();
        }

        task.State = "Paused";
        Notice = "Prototype: the owner paused further task execution.";
        RefreshScope();
        RefreshWorkflow();
    }

    [RelayCommand]
    private void RetryTask()
    {
        if (SelectedTask is not { } task || !task.CanRetry)
        {
            return;
        }

        task.PriorWorkflowSteps = Workflow;

        task.State = task.Dependency == "None" ? "Ready" : "Blocked";
        Notice = "Prototype: the failed task is queued for a new readiness assessment.";
        RefreshScope();
        RefreshWorkflow();
    }

    [RelayCommand]
    private void CancelTask()
    {
        if (SelectedTask is not { } task || !task.CanCancel)
        {
            return;
        }

        task.PriorWorkflowSteps = Workflow;
        task.State = "Canceled";
        Notice = "Prototype: task cancellation recorded.";
        RefreshScope();
        RefreshWorkflow();
    }

    [RelayCommand]
    private void RefreshMergeStatus()
    {
        if (SelectedTask is not { IsAwaitingMerge: true, } task)
        {
            return;
        }

        CheckPendingMerges();
        Notice = task.State == "Completed" ? "Prototype: merge observed. Task completed." : "Prototype: proposal remains open.";
    }

    public void CheckPendingMerges()
    {
        var completed = false;
        foreach (var project in Workspaces.SelectMany(workspace => workspace.Groups).SelectMany(group => group.AllProjects))
        {
            foreach (var task in project.Tasks.Where(task => task.IsAwaitingMerge))
            {
                task.LastMergeCheck = DateTimeOffset.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                task.ObservedMergeState = task.SampleMergeState;
                if (task.ObservedMergeState == "Merged")
                {
                    RecordMerge(project, task);
                    completed = true;
                }
            }
        }

        if (!completed)
        {
            return;
        }

        RefreshScope();
        if (SelectedTask is null)
        {
            return;
        }

        RefreshWorkflow();
    }

    private static void RecordMerge(PrototypeProject project, PrototypeTask task)
    {
        task.PriorWorkflowSteps = PrototypeWorkflowData.ForTask(task).Select(step => step.Stage == "Merge"
            ? step with { State = "Completed", Summary = "Observed integration into the target branch.", }
            : step).ToArray();
        task.Delivery = $"{task.NativeProposal} · Merged";
        task.State = "Completed";
        foreach (var dependent in project.Tasks.Where(item => item.State == "Blocked" && item.Prerequisites.Count > 0))
        {
            if (dependent.Prerequisites.All(reference => project.Tasks.Any(item => item.State == "Completed"
                && reference.StartsWith(item.Reference + " ·", StringComparison.Ordinal))))
            {
                dependent.State = "Ready";
            }
        }
    }

    [RelayCommand]
    private void OpenDependency()
    {
        if (SelectedTask is not { } task)
        {
            return;
        }

        var prerequisites = task.Prerequisites;
        var reference = SelectedPrerequisite ?? (prerequisites.Count > 0 ? prerequisites[0] : null);
        var dependency = SelectedProject.Tasks.FirstOrDefault(
            item => reference?.StartsWith(item.Reference + " ·", StringComparison.Ordinal) == true);
        if (dependency is not null)
        {
            RememberLocation();
            SelectedTask = dependency;
        }
        else
        {
            Notice = task.Dependency == "None"
                ? "This task has no prerequisite." : "Prototype: external dependency opens the linked repository issue.";
        }
    }

    [RelayCommand]
    private void AddDependency()
    {
        if (SelectedTask is not { } task || !task.CanChangeDependencies || SuggestedDependency is not { } dependency || task == dependency)
        {
            Notice = "Choose a different task in this project as a prerequisite.";
            return;
        }

        var link = $"{dependency.Reference} · {dependency.Title}";
        if (task.Dependency.Contains(link, StringComparison.Ordinal))
        {
            Notice = "The prerequisite is already listed.";
            return;
        }

        if (DependsOn(dependency, task, []))
        {
            Notice = "This prerequisite would create a dependency cycle.";
            return;
        }

        task.Dependency = task.Dependency == "None" ? link : $"{task.Dependency}\n{link}";
        SelectedPrerequisite = link;
        if (task.State is not ("Backlog" or "Paused"))
        {
            task.State = "Blocked";
        }

        RefreshScope();
        RefreshWorkflow();
        Notice = $"Prototype: {task.Reference} waits for {dependency.Reference}.";
    }

    private bool DependsOn(PrototypeTask candidate, PrototypeTask target, HashSet<PrototypeTask> visited)
    {
        if (candidate == target)
        {
            return true;
        }

        if (!visited.Add(candidate))
        {
            return false;
        }

        return SelectedProject.Tasks.Any(task => candidate.Prerequisites.Any(reference =>
            reference.StartsWith(task.Reference + " ·", StringComparison.Ordinal)) && DependsOn(task, target, visited));
    }

    [RelayCommand]
    private void RemoveDependency()
    {
        if (SelectedTask is not { } task || !task.CanChangeDependencies || SelectedPrerequisite is not { } reference)
        {
            return;
        }

        var remaining = task.Prerequisites.Where(item => item != reference).ToArray();
        task.Dependency = remaining.Length == 0 ? "None" : string.Join('\n', remaining);
        SelectedPrerequisite = remaining.FirstOrDefault();
        if (remaining.Length == 0 && task.State == "Blocked")
        {
            task.State = "Ready";
        }

        Notice = "Prototype: prerequisite removed.";
        RefreshScope();
        RefreshWorkflow();
    }

    [RelayCommand]
    private void Discover()
    {
        var project = SelectedProject;
        const string title = "Review architecture and verification coverage";
        var existing = project.Tasks.FirstOrDefault(task => task.Title == title);
        if (existing is not null)
        {
            ChatMessages.Add(new PrototypeMessage("Audit agent", $"The sample finding is already tracked as {existing.Reference}."));
            return;
        }

        ChatMessages.Add(new PrototypeMessage("Audit agent",
            "Example audit: compare recent integrated changes with the architecture and verification guidance. "
            + "A focused review could clarify missing boundary checks."));
        var draft = PrepareIssue(project, title, "Evaluate recent changes against repository architecture and verification guidance. "
            + "Report concrete evidence and acceptance checks for any confirmed gap.", project.QueueAuditIssues);
        AddProposal(project, draft, ChatMessages, project.QueueAuditIssues);
        RefreshScope();
    }

    [RelayCommand]
    private void SummarizeChanges()
    {
        var completed = ScopeTasks.Where(task => task.State == "Completed").Select(task => $"{task.Reference} {task.Title}").ToArray();
        var open = ScopeTasks.Count(task => task.State == "Awaiting merge");
        var blocked = ScopeTasks.Count(task => task.State == "Blocked");
        var integrated = completed.Length == 0 ? "No integrated changes in the sample period." : string.Join("\n", completed);
        ChatMessages.Add(new PrototypeMessage("Activity summary",
            $"Recent changes · sample\nIntegrated: {completed.Length}\n{integrated}\nAwaiting merge: {open} · Blocked: {blocked}"));
    }

    [RelayCommand]
    private void AnalyzeIssue()
    {
        if (SelectedTask is not { } task)
        {
            return;
        }

        task.IssueAnalysis = $"Illustrative analysis of {task.Reference}: confirm the environment and reproduction steps, "
                             + "inspect relevant code and existing issues, and define concrete acceptance criteria.";
        task.CommentDraft = "Thanks for the report. Could you provide a minimal reproduction and confirm the repository revision? "
                            + "We will use this information to establish a verifiable outcome.";
    }

    [RelayCommand]
    private void PreviewComment()
    {
        if (SelectedTask is not { } task || string.IsNullOrWhiteSpace(task.CommentDraft))
        {
            Notice = "Prepare a comment before previewing publication.";
            return;
        }

        if (SelectedProject.Comments.Mode == "Automatic")
        {
            task.Conversation.Add(new("DevAgents", "Prototype: published the agent-prepared comment."));
            return;
        }

        var approve = new RelayCommand(() => task.Conversation.Add(new("DevAgents", "Prototype: approved the native comment.")));
        task.Conversation.Add(new("Issue Author", task.CommentDraft, "Approve comment",
            SelectedProject.Comments.IsAvailable ? approve : null));
    }

    private void RequestSettings(PrototypeSettingsViewModel settings)
    {
        Settings = settings;
        SettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    private static PrototypeIssueProposal PrepareIssue(PrototypeProject project, string title, string objective, bool enroll)
    {
        return new(title, objective, enroll ? project.TaskLabel : "", enroll ? project.TaskMilestone : "",
            enroll ? project.TaskAssignee : "");
    }

    private void RefreshScope()
    {
        OnPropertyChanged(nameof(TaskCount));
        OnPropertyChanged(nameof(TaskCountSummary));
        OnPropertyChanged(nameof(StatusSummary));
        OnPropertyChanged(nameof(ActiveAgents));
        OnPropertyChanged(nameof(ActiveAgentRows));
        OnPropertyChanged(nameof(HasActiveAgents));
        OnPropertyChanged(nameof(StatusItems));
        OnPropertyChanged(nameof(DependencyLinks));
        OnPropertyChanged(nameof(ScopeReviews));
        OnPropertyChanged(nameof(HasDependencyLinks));
        OnPropertyChanged(nameof(HeaderBreadcrumbs));
        OnPropertyChanged(nameof(ScopeName));
        OnPropertyChanged(nameof(ScopeInfo));
        OnPropertyChanged(nameof(ScopeChildren));
        OnPropertyChanged(nameof(HasScopeChildren));
        OnPropertyChanged(nameof(ScopeProjects));
        OnPropertyChanged(nameof(ShowProjectTools));
        OnPropertyChanged(nameof(ShowProjectPicker));
        OnPropertyChanged(nameof(CanCreateTask));
        OnPropertyChanged(nameof(ChatMessages));
        OnPropertyChanged(nameof(ChatTitle));
        OnPropertyChanged(nameof(DisplayedTasks));
        OnPropertyChanged(nameof(DependencyGraph));
        OnPropertyChanged(nameof(ChatAction));
    }

    private void RefreshWorkflow()
    {
        SelectedWorkflowGroup = null;
        Workflow = PrototypeWorkflowAllocation.Assign(PrototypeWorkflowData.ForTask(TaskDetails), EffectiveAllocation(),
            SelectedProject.IndependentReviewer);
        WorkflowGroups = PrototypeWorkflowGroup.Create(Workflow, step => SelectedStep = step, group => SelectedWorkflowGroup = group);
        SelectedStep = (TaskDetails.State == "Review" ? Workflow.LastOrDefault(step => step.Stage == "Review") : null)
                       ?? Workflow.LastOrDefault(step =>
                           step.State is "Running" or "Ready for owner" or "Waiting for merge" or "Failed" or "Canceled" or "Paused"
                               or "Blocked")
                       ?? (TaskDetails.State == "Completed" ? Workflow[^1] : Workflow[0]);
    }

    private string EffectiveAllocation()
    {
        if (TaskDetails.AgentAllocation != "Use project default")
        {
            return TaskDetails.AgentAllocation;
        }

        return SelectedProject.AgentAllocation == "Use workspace default"
            ? WorkspaceSettings.AgentAllocation : SelectedProject.AgentAllocation;
    }

    public void RefreshAllocationPreview()
    {
        if (SelectedTask is null)
        {
            return;
        }

        RefreshWorkflow();
    }

    private void RememberLocation()
    {
        _history.Push(CaptureLocation());
        _forwardHistory.Clear();
        NotifyNavigation();
    }

    private PrototypeLocation CaptureLocation()
    {
        return new(Page, SelectedTask, SelectedReview,
            StatusFilters.Where(filter => filter.IsSelected).Select(filter => filter.Name).ToArray(),
            SearchText, SortColumn, SortDescending, TaskTab, SelectedStep, TaskView);
    }

    private void RestoreLocation(PrototypeLocation location)
    {
        TaskListSelection = null;
        SelectedTask = location.Task;
        SelectedReview = location.Review;
        Page = location.Page;
        SetStatusSelection(location.Statuses);
        SearchText = location.Search;
        SortColumn = location.Sort;
        SortDescending = location.Descending;
        TaskView = location.TaskView;
        TaskTab = location.TaskTab;
        if (location.Step is not { } step)
        {
            return;
        }

        SelectedStep = Workflow.FirstOrDefault(item => item.Stage == step.Stage && item.Iteration == step.Iteration
            && item.Slice == step.Slice)
                       ?? SelectedStep;
    }

    private void NotifyNavigation()
    {
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(BackTooltip));
        OnPropertyChanged(nameof(CanGoForward));
        OnPropertyChanged(nameof(ForwardTooltip));
    }

    private sealed record PrototypeLocation(
        PrototypePage Page, PrototypeTask? Task, PrototypeCodeReview? Review, string[] Statuses,
        string Search, string Sort, bool Descending,
        string TaskTab, PrototypeWorkflowStep? Step, string TaskView);
}