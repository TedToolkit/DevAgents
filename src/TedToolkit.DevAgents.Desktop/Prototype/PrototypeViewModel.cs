using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeViewModel : ObservableObject
{
    private static readonly PrototypeIssue EmptyIssue = new(0, "", "", "");

    private static readonly PrototypeWorkflowStep EmptyStep = new("", "", "Waiting", "Select a workflow stage.", "", []);

    private readonly PrototypeTask _emptyTask = new(0, "", "");

    private string _lastRequest = "";

    public PrototypeViewModel()
    {
        SelectedGroup = Groups[0];
        SelectedProject = SelectedGroup.Projects[0];
        SelectedNavigation = SelectedProject;
    }

    public IReadOnlyList<PrototypeGroup> Groups { get; } = PrototypeData.CreateGroups();

    public IReadOnlyList<string> Filters { get; } = ["All", "Ready", "Running", "Blocked", "Review", "Backlog", "Completed",];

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
    [NotifyPropertyChangedFor(nameof(IssueDetails))]
    public partial PrototypeIssue? SelectedIssue { get; set; }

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
    public partial string IssueAnalysis { get; set; } = "Select an issue and analyze its report.";

    [ObservableProperty]
    public partial string CommentDraft { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTasks), nameof(ShowTask), nameof(ShowIssues), nameof(ShowSettings))]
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
            return GroupScope ? $"{SelectedGroup.Projects.Count} projects" : SelectedProject.Branch;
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
            return GroupScope ? SelectedGroup.Projects.SelectMany(project => project.Tasks) : SelectedProject.Tasks;
        }
    }

    public PrototypeIssue IssueDetails
    {
        get
        {
            return SelectedIssue ?? EmptyIssue;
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

    public bool ShowIssues
    {
        get
        {
            return Page == PrototypePage.Issues;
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
        SelectedIssue = value.Issues.FirstOrDefault();
        Notice = "";
    }

    partial void OnSelectedNavigationChanged(object? value)
    {
        switch (value)
        {
            case PrototypeGroup group:
                SelectedGroup = group;
                GroupScope = true;
                SelectedProject = group.Projects[0];
                break;
            case PrototypeProject project:
                SelectedGroup = Groups.First(group => group.Projects.Contains(project));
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
        if (value is not null)
        {
            SelectedProject = Groups.SelectMany(group => group.Projects).First(project => project.Name == value.ProjectName);
            Page = PrototypePage.Task;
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
        if (value is not null)
        {
            SelectedTask = value;
        }
    }

    partial void OnSelectedIssueChanged(PrototypeIssue? value)
    {
        IssueAnalysis = value is null ? "Select an issue." : "Ready to analyze this issue and propose a reply.";
        CommentDraft = "";
    }

    [RelayCommand]
    private void OpenTasks()
    {
        TaskListSelection = null;
        SelectedTask = null;
        Page = PrototypePage.Tasks;
        Filter = "All";
        _lastRequest = "";
        ChatInput = "";
    }

    [RelayCommand]
    private void OpenIssues()
    {
        SelectedTask = null;
        Page = PrototypePage.Issues;
    }

    [RelayCommand]
    private void OpenSettings()
    {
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
        OpenTasks();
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
        if (SelectedIssue is not { } issue)
        {
            return;
        }

        IssueAnalysis = $"Illustrative analysis of {issue.Reference}: confirm the environment and reproduction steps, "
                        + "inspect relevant code and existing issues, and define concrete acceptance criteria.";
        CommentDraft = "Thanks for the report. Could you provide a minimal reproduction and confirm the repository revision? "
                       + "We will use this information to establish a verifiable outcome.";
    }

    [RelayCommand]
    private void PreviewComment()
    {
        Notice = string.IsNullOrWhiteSpace(CommentDraft)
            ? "Prepare a comment before previewing publication."
            : "Prototype: the comment is ready for the repository publication step.";
    }

    [RelayCommand]
    private void CreateFromIssue()
    {
        if (SelectedIssue is not { } issue)
        {
            return;
        }

        var task = SelectedProject.Tasks.FirstOrDefault(item => item.Number == issue.Number);
        if (task is null)
        {
            task = new(issue.Number, issue.Title, issue.Body) { ProjectName = SelectedProject.Name, };
            SelectedProject.Tasks.Add(task);
        }

        Filter = "All";
        SelectedTask = task;
        RefreshScope();
        Notice = $"Prototype: {task.Reference} is in the task backlog.";
    }

    [RelayCommand]
    private void SaveSettings()
    {
        Notice = $"Prototype: settings for {SelectedProject.Name} were updated for this session.";
    }

    private PrototypeTask AddTask(string title, string objective)
    {
        if (GroupScope && SelectedTask is null && TaskTargetProject is { } target)
        {
            SelectedProject = target;
        }

        var number = SelectedProject.Tasks.Select(task => task.Number).Concat(SelectedProject.Issues.Select(issue => issue.Number))
            .DefaultIfEmpty().Max() + 1;
        var task = new PrototypeTask(number, title, objective) { ProjectName = SelectedProject.Name, };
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
        SelectedStep = Workflow.FirstOrDefault(step => step.State is "Running" or "Needs review") ?? Workflow[0];
    }
}