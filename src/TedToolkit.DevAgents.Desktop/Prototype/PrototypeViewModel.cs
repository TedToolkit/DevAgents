using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeViewModel : ObservableObject
{
    private static readonly PrototypeWorkflowStep EmptyStep = new("", "", "Waiting", "Select a workflow stage.", "", []);

    private readonly PrototypeTask _emptyTask = new(0, "", "");

    private readonly Stack<PrototypeLocation> _history = [];

    private string _lastRequest = "";

    public PrototypeViewModel()
    {
        NavigationRoots = Groups.Cast<object>().ToArray();
        SelectedGroup = Groups[0];
        SelectedProject = SelectedGroup.Projects[0];
        SelectedNavigation = SelectedProject;
    }

    public IReadOnlyList<PrototypeGroup> Groups { get; } = PrototypeData.CreateGroups();

    public object[] NavigationRoots { get; }

    public IReadOnlyList<string> Filters { get; } = ["All", "Ready", "Running", "Blocked", "Review", "Backlog", "Completed",];

    public IReadOnlyList<string> TaskTabs { get; } = ["Workflow", "Description", "Acceptance", "Delivery",];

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
                PrototypePage.Settings => "Back to project settings",
                PrototypePage.Guidance => "Back to engineering rules",
                _ => "Back to tasks",
            };
        }
    }

    public PrototypeGuidance WorkspaceGuidance { get; } = new()
    {
        Architecture = "Keep module responsibilities explicit and prefer small, coherent changes.",
        Coding = "Follow shared C# conventions, reuse existing libraries, and keep implementation readable.",
        Verification = "Run the repository's applicable build and tests, and retain candidate-specific evidence.",
    };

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
    public partial PrototypeProject SelectedProject { get; set; } = null!;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChatMessages), nameof(ChatTitle), nameof(ChatAction), nameof(TaskDetails), nameof(CanCreateTask))]
    public partial PrototypeTask? SelectedTask { get; set; }

    [ObservableProperty]
    public partial PrototypeTask? TaskListSelection { get; set; }

    [ObservableProperty]
    public partial PrototypeTask? SuggestedDependency { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayedTasks))]
    public partial string Filter { get; set; } = "All";

    [ObservableProperty]
    public partial IReadOnlyList<PrototypeWorkflowStep> Workflow { get; set; } = [];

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
    [NotifyPropertyChangedFor(nameof(GuidanceDetails), nameof(GuidanceTitle), nameof(GuidanceSources))]
    public partial bool WorkspaceRules { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTasks), nameof(ShowTask), nameof(ShowGuidance), nameof(ShowSettings))]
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

    public PrototypeGuidance GuidanceDetails
    {
        get
        {
            return WorkspaceRules ? WorkspaceGuidance : SelectedGroup.Guidance;
        }
    }

    public string GuidanceTitle
    {
        get
        {
            return WorkspaceRules ? "Workspace engineering rules" : $"{SelectedGroup.NamespacePath} engineering rules";
        }
    }

    public string GuidanceSources
    {
        get
        {
            return WorkspaceRules ? "Default guidance for registered repositories."
                : "Workspace defaults and ancestor group rules are inherited.";
        }
    }

    public string ProjectGuidanceSources
    {
        get
        {
            return $"Workspace defaults → {SelectedGroup.NamespacePath} → {SelectedProject.Name} → selected repository documentation";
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
                   + $"{ScopeTasks.Count(task => task.State == "Completed")} completed";
        }
    }

    public string ActiveAgents
    {
        get
        {
            return $"Agents active: {ScopeTasks.Count(task => task.State == "Running")}";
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
            return SelectedTask is null ? "Create task from request" : "Create blocking follow-up";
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

    public bool ShowGuidance
    {
        get
        {
            return Page == PrototypePage.Guidance;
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

    public bool ShowSettings
    {
        get
        {
            return Page == PrototypePage.Settings;
        }
    }

    partial void OnSelectedProjectChanged(PrototypeProject value)
    {
        Notice = "";
        OnPropertyChanged(nameof(ProjectGuidanceSources));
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
        OnPropertyChanged(nameof(GuidanceDetails));
        OnPropertyChanged(nameof(GuidanceTitle));
        OnPropertyChanged(nameof(ProjectGuidanceSources));
        OpenTasks();
        RefreshScope();
    }

    partial void OnSelectedTaskChanged(PrototypeTask? value)
    {
        _lastRequest = "";
        ChatInput = "";
        SuggestedDependency = null;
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
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(BackTooltip));
        TaskListSelection = null;
        SelectedTask = null;
        Page = PrototypePage.Tasks;
        Filter = "All";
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

        TaskListSelection = null;
        SelectedTask = location.Task;
        Page = location.Page;
        WorkspaceRules = location.WorkspaceRules;
        Filter = location.Filter;
        TaskTab = location.TaskTab;
        if (location.Step is { } step)
        {
            SelectedStep = Workflow.FirstOrDefault(item => item.Stage == step.Stage && item.Iteration == step.Iteration) ?? SelectedStep;
        }

        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(BackTooltip));
    }

    [RelayCommand]
    private void OpenWorkspaceRules()
    {
        if (Page == PrototypePage.Guidance && WorkspaceRules)
        {
            return;
        }

        RememberLocation();
        SelectedTask = null;
        WorkspaceRules = true;
        Page = PrototypePage.Guidance;
    }

    [RelayCommand]
    private void OpenGroupRules()
    {
        if (Page == PrototypePage.Guidance && !WorkspaceRules)
        {
            return;
        }

        RememberLocation();
        SelectedTask = null;
        WorkspaceRules = false;
        Page = PrototypePage.Guidance;
    }

    [RelayCommand]
    private void OpenSettings()
    {
        if (Page == PrototypePage.Settings)
        {
            return;
        }

        RememberLocation();
        SelectedTask = null;
        Page = PrototypePage.Settings;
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

        var link = $"{task.Reference} · Owner follow-up";
        original.Dependency = original.Dependency == "None" ? link : $"{original.Dependency}\n{link}";
        original.State = "Blocked";
        RefreshScope();
        Notice = $"Prototype: {original.Reference} now waits for {task.Reference}.";
    }

    [RelayCommand]
    private void PermitTask()
    {
        if (SelectedTask is not { } task)
        {
            return;
        }

        task.Eligibility = "Allowed";
        if (task.State is "Backlog" or "Blocked" && task.Dependency == "None")
        {
            task.State = "Ready";
        }

        Notice = "Prototype: the task is eligible under the illustrated policy.";
        RefreshScope();
        RefreshWorkflow();
    }

    [RelayCommand]
    private void HoldTask()
    {
        if (SelectedTask is not { } task)
        {
            return;
        }

        task.Eligibility = "Needs approval";
        task.State = "Blocked";
        Notice = "Prototype: agent execution is on hold for this task.";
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

        var dependency = SelectedProject.Tasks.FirstOrDefault(
            item => task.Dependency.StartsWith(item.Reference + " ·", StringComparison.Ordinal));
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
        if (SelectedTask is not { } task || SuggestedDependency is not { } dependency || task == dependency)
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

        task.Dependency = task.Dependency == "None" ? link : $"{task.Dependency}\n{link}";
        task.State = "Blocked";
        RefreshScope();
        RefreshWorkflow();
        Notice = $"Prototype: {task.Reference} waits for {dependency.Reference}.";
    }

    [RelayCommand]
    private void Discover()
    {
        var task = AddTask("Discover repository maintenance opportunities",
            "Inspect the repository and its issue backlog for actionable findings.");
        task.Eligibility = "Allowed";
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

    [RelayCommand]
    private void SaveSettings()
    {
        Notice = $"Prototype: settings for {SelectedProject.Name} were updated for this session.";
    }

    [RelayCommand]
    private void SaveGuidance()
    {
        Notice = $"Prototype: {GuidanceTitle} updated for this session.";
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
    }

    private void RefreshWorkflow()
    {
        Workflow = PrototypeWorkflowData.ForTask(TaskDetails);
        SelectedStep = Workflow.LastOrDefault(step => step.State is "Running" or "Ready for owner")
                       ?? (TaskDetails.State == "Completed" ? Workflow[^1] : Workflow[0]);
    }

    private void RememberLocation()
    {
        _history.Push(new PrototypeLocation(Page, SelectedTask, Filter, TaskTab, WorkspaceRules, SelectedStep));
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(BackTooltip));
    }

    private sealed record PrototypeLocation(
        PrototypePage Page, PrototypeTask? Task, string Filter, string TaskTab, bool WorkspaceRules, PrototypeWorkflowStep? Step);
}