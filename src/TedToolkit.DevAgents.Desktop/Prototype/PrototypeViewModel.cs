using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeViewModel : ObservableObject
{
    private static readonly PrototypeWorkflowStep EmptyStep = new("", "", "Waiting", "Select a workflow stage.", "", []);

    private readonly PrototypeTask _emptyTask = new(0, "", "");

    private readonly Stack<PrototypeLocation> _history = [];

    private readonly Stack<PrototypeLocation> _forwardHistory = [];

    private string _lastRequest = "";

    public PrototypeViewModel()
    {
        NavigationRoots = Groups.Cast<object>().ToArray();
        SelectedGroup = Groups[0];
        SelectedProject = SelectedGroup.Projects[0];
        SelectedNavigation = SelectedProject;
        WorkspaceSettings.PropertyChanged += (_, _) => OnPropertyChanged(nameof(ActiveAgents));
    }

    public IReadOnlyList<PrototypeGroup> Groups { get; } = PrototypeData.CreateGroups();

    public object[] NavigationRoots { get; }

    public IReadOnlyList<string> Filters { get; } =
        ["All", "Ready", "Running", "Blocked", "Review", "Backlog", "Paused", "Completed", "Failed", "Canceled",];

    public IReadOnlyList<string> TaskTabs { get; } = ["Workflow", "Description", "Acceptance", "Delivery",];

    public event EventHandler? SettingsRequested;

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

    public PrototypeGuidance WorkspaceGuidance { get; } = new()
    {
        Architecture = "Keep module responsibilities explicit and prefer small, coherent changes.",
        Coding = "Follow shared C# conventions, reuse existing libraries, and keep implementation readable.",
        Verification = "Run the repository's applicable build and tests, and retain candidate-specific evidence.",
    };

    public PrototypeWorkspaceSettings WorkspaceSettings { get; } = new();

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
    [NotifyPropertyChangedFor(nameof(CanCreateTask))]
    public partial PrototypeProject? TaskTargetProject { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayedTasks), nameof(ChatMessages), nameof(ChatTitle), nameof(TaskCount))]
    [NotifyPropertyChangedFor(nameof(ScopeName), nameof(ScopeInfo), nameof(StatusSummary))]
    [NotifyPropertyChangedFor(nameof(DependencyOptions), nameof(DependencyGraph))]
    public partial PrototypeProject SelectedProject { get; set; } = null!;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChatMessages), nameof(ChatTitle), nameof(ChatAction), nameof(TaskDetails), nameof(CanCreateTask))]
    [NotifyPropertyChangedFor(nameof(DependencyOptions))]
    public partial PrototypeTask? SelectedTask { get; set; }

    [ObservableProperty]
    public partial PrototypeTask? TaskListSelection { get; set; }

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
    [NotifyPropertyChangedFor(nameof(DisplayedTasks))]
    public partial string Filter { get; set; } = "All";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTaskList), nameof(DependencyGraph))]
    public partial bool ShowDependencyGraph { get; set; }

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
            return PrototypeDependencyGraph.Create(SelectedProject.Tasks, task =>
            {
                RememberLocation();
                SelectedTask = task;
            });
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkflowOverview))]
    public partial IReadOnlyList<PrototypeWorkflowStep> Workflow { get; set; } = [];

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

    [ObservableProperty]
    public partial string ChatInput { get; set; } = "";

    [ObservableProperty]
    public partial string Notice { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowWorkflow), nameof(ShowDescription), nameof(ShowAcceptance), nameof(ShowDelivery))]
    public partial string TaskTab { get; set; } = "Workflow";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTasks), nameof(ShowTask))]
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
            return GroupScope ? SelectedGroup.Name : SelectedProject.Name;
        }
    }

    public string ScopeInfo
    {
        get
        {
            return GroupScope ? $"{SelectedGroup.AllProjects.Count()} projects · {SelectedGroup.Provider}" : SelectedProject.Branch;
        }
    }

    public bool ShowProjectTools
    {
        get
        {
            return !GroupScope;
        }
    }

    public bool CanCreateTask
    {
        get
        {
            return !GroupScope || SelectedTask is not null || TaskTargetProject is not null;
        }
    }

    private IEnumerable<PrototypeTask> ScopeTasks
    {
        get
        {
            return GroupScope ? SelectedGroup.AllProjects.SelectMany(project => project.Tasks) : SelectedProject.Tasks;
        }
    }

    public IEnumerable<PrototypeTask> DisplayedTasks
    {
        get
        {
            return Filter == "All" ? ScopeTasks : ScopeTasks.Where(task => task.State == Filter);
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

    public ObservableCollection<PrototypeMessage> ChatMessages
    {
        get
        {
            return SelectedTask?.Conversation ?? (GroupScope ? SelectedGroup.Conversation : SelectedProject.Conversation);
        }
    }

    public string ChatTitle
    {
        get
        {
            return SelectedTask is { } task ? $"Task {task.Reference} conversation" : $"{ScopeName} chat";
        }
    }

    public string ChatAction
    {
        get
        {
            return SelectedTask switch
            {
                null => "Create task from request",
                { State: "Completed" or "Canceled", } => "Create follow-up task",
                _ => "Create blocking follow-up",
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
                SelectedGroup = group;
                GroupScope = true;
                SelectedProject = group.AllProjects.FirstOrDefault() ?? SelectedProject;
                break;
            case PrototypeProject project:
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

    partial void OnSelectedTaskChanged(PrototypeTask? value)
    {
        _lastRequest = "";
        ChatInput = "";
        SuggestedDependency = null;
        SelectedPrerequisite = value?.Prerequisites.FirstOrDefault();
        if (value is not null)
        {
            SelectedProject = Groups.SelectMany(group => group.AllProjects).First(project => project.Remote == value.ProjectRemote);
            Page = PrototypePage.Task;
            TaskTab = value.State == "Backlog" ? "Description" : "Workflow";
            RefreshWorkflow();
        }
        else
        {
            Workflow = [];
            SelectedStep = null;
        }
    }

    partial void OnTaskListSelectionChanged(PrototypeTask? value)
    {
        if (value is not null && value != SelectedTask)
        {
            RememberLocation();
            SelectedTask = value;
        }
    }

    [RelayCommand]
    private void OpenTasks()
    {
        _history.Clear();
        _forwardHistory.Clear();
        NotifyNavigation();
        TaskListSelection = null;
        SelectedTask = null;
        Page = PrototypePage.Tasks;
        Filter = "All";
        ShowDependencyGraph = false;
        _lastRequest = "";
        ChatInput = "";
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

    [RelayCommand]
    private void OpenWorkspaceRules()
    {
        RequestSettings(new PrototypeSettingsViewModel("Workspace engineering rules", "Workspace", WorkspaceGuidance,
            "devagents.workspace.json · docs/", SelectedProject, false, WorkspaceSettings, true));
    }

    [RelayCommand]
    private void OpenGroupRules()
    {
        RequestSettings(new PrototypeSettingsViewModel("Group engineering rules", SelectedGroup.Tooltip, SelectedGroup.Guidance,
            GuidancePath(SelectedGroup), SelectedProject, false, WorkspaceSettings));
    }

    [RelayCommand]
    private void OpenSettings()
    {
        var group = Groups.SelectMany(item => item.AllGroups).First(item => item.Projects.Contains(SelectedProject));
        var sources = $"{GuidancePath(group)} → {SelectedProject.Name} → repository documentation";
        RequestSettings(new PrototypeSettingsViewModel("Project settings", SelectedProject.Remote, SelectedProject.Guidance,
            sources, SelectedProject, true, WorkspaceSettings));
    }

    [RelayCommand]
    private void NewTask()
    {
        if (!CanCreateTask)
        {
            return;
        }

        AddTask("New development task", "Describe the expected outcome and acceptance criteria.");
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
        var objective = string.IsNullOrWhiteSpace(_lastRequest) ? "Review the requested follow-up with the project owner." : _lastRequest;
        var title = original is null ? objective.Split('\n')[0] : $"Follow up on {original.Reference}";
        var task = AddTask(title.Length > 72 ? title[..72] : title, objective);
        if (original is null)
        {
            return;
        }

        if (original.State is "Completed" or "Canceled")
        {
            Notice = $"Prototype: follow-up {task.Reference} was created for {original.Reference}.";
            return;
        }

        var link = $"{task.Reference} · Owner follow-up";
        original.Dependency = original.Dependency == "None" ? link : $"{original.Dependency}\n{link}";
        if (original.State is not ("Backlog" or "Paused" or "Failed"))
        {
            original.State = "Blocked";
        }

        RefreshScope();
        Notice = $"Prototype: {original.Reference} now waits for {task.Reference}.";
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
    private void AcceptResult()
    {
        if (SelectedTask is not { } task || !task.CanAcceptResult)
        {
            return;
        }

        task.PriorWorkflowSteps = Workflow.Select(step => step.State == "Ready for owner"
            ? step with { State = "Completed", Summary = "The owner accepted the reviewed result." }
            : step).ToArray();
        task.State = "Completed";
        Notice = "Prototype: result accepted. Dependent tasks can be reassessed.";
        RefreshScope();
        RefreshWorkflow();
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
        var task = AddTask("Discover repository maintenance opportunities",
            "Inspect the repository and its issue backlog for actionable findings.");
        task.State = "Running";
        task.Agent = "Discovery agent";
        RefreshScope();
        RefreshWorkflow();
        ChatMessages.Add(new PrototypeMessage("Discovery agent",
            "Example finding: the open issue backlog contains reports that may need reproduction and prioritization. "
            + "I would propose an evidence-backed investigation task and check for existing issues before publication."));
        Notice = "A discovery task is open in this prototype.";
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
        Notice = string.IsNullOrWhiteSpace(SelectedTask?.CommentDraft)
            ? "Prepare a comment before previewing publication."
            : "Prototype: the comment is ready for the repository publication step.";
    }

    private string GuidancePath(PrototypeGroup group)
    {
        var ancestors = Groups.SelectMany(item => item.AllGroups)
            .Where(item => item.Server == group.Server && item.Provider == group.Provider
                && (item == group || group.NamespacePath.StartsWith(item.NamespacePath + '/', StringComparison.Ordinal)))
            .OrderBy(item => item.NamespacePath.Length).Select(item => item.Name);
        return string.Join(" → ", ancestors.Prepend("Workspace defaults"));
    }

    private void RequestSettings(PrototypeSettingsViewModel settings)
    {
        Settings = settings;
        SettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    private PrototypeTask AddTask(string title, string objective)
    {
        RememberLocation();
        if (GroupScope && SelectedTask is null && TaskTargetProject is { } target)
        {
            SelectedProject = target;
        }

        var number = SelectedProject.Tasks.Select(task => task.Number).DefaultIfEmpty().Max() + 1;
        var task = new PrototypeTask(number, title, objective)
        {
            ProjectName = SelectedProject.Name,
            ProjectRemote = SelectedProject.Remote,
        };
        Filter = "All";
        SelectedProject.Tasks.Add(task);
        SelectedTask = task;
        RefreshScope();
        return task;
    }

    private void RefreshScope()
    {
        OnPropertyChanged(nameof(TaskCount));
        OnPropertyChanged(nameof(StatusSummary));
        OnPropertyChanged(nameof(ActiveAgents));
        OnPropertyChanged(nameof(DisplayedTasks));
        OnPropertyChanged(nameof(DependencyGraph));
        OnPropertyChanged(nameof(ChatAction));
    }

    private void RefreshWorkflow()
    {
        Workflow = PrototypeWorkflowData.ForTask(TaskDetails);
        SelectedStep = (TaskDetails.State == "Review" ? Workflow.LastOrDefault(step => step.Stage == "Review") : null)
                       ?? Workflow.LastOrDefault(step =>
                           step.State is "Running" or "Ready for owner" or "Failed" or "Canceled" or "Paused" or "Blocked")
                       ?? (TaskDetails.State == "Completed" ? Workflow[^1] : Workflow[0]);
    }

    private void RememberLocation()
    {
        _history.Push(CaptureLocation());
        _forwardHistory.Clear();
        NotifyNavigation();
    }

    private PrototypeLocation CaptureLocation()
    {
        return new(Page, SelectedTask, Filter, TaskTab, SelectedStep, ShowDependencyGraph);
    }

    private void RestoreLocation(PrototypeLocation location)
    {
        TaskListSelection = null;
        SelectedTask = location.Task;
        Page = location.Page;
        Filter = location.Filter;
        ShowDependencyGraph = location.ShowDependencyGraph;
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
        PrototypePage Page, PrototypeTask? Task, string Filter, string TaskTab, PrototypeWorkflowStep? Step, bool ShowDependencyGraph);
}