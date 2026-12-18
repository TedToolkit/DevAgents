using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeViewModel : ObservableObject
{
    private static readonly PrototypeIssue EmptyIssue = new(0, "", "", "");

    private readonly PrototypeTask _emptyTask = new(0, "", "");

    private string _lastRequest = "";

    public PrototypeViewModel()
    {
        SelectedProject = Projects[0];
    }

    public IReadOnlyList<PrototypeProject> Projects { get; } = PrototypeData.CreateProjects();

    public IReadOnlyList<string> Filters { get; } = ["All tasks", "Ready", "Running", "Blocked", "Review", "Backlog", "Completed",];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayedTasks), nameof(ChatMessages), nameof(ChatTitle), nameof(TaskCount))]
    public partial PrototypeProject SelectedProject { get; set; } = null!;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChatMessages), nameof(ChatTitle), nameof(ChatAction), nameof(TaskDetails))]
    public partial PrototypeTask? SelectedTask { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IssueDetails))]
    public partial PrototypeIssue? SelectedIssue { get; set; }

    [ObservableProperty]
    public partial PrototypeTask? SuggestedDependency { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayedTasks))]
    public partial string Filter { get; set; } = "All tasks";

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
            return Filter == "All tasks" ? SelectedProject.Tasks : SelectedProject.Tasks.Where(task => task.State == Filter);
        }
    }

    public int TaskCount
    {
        get
        {
            return SelectedProject.Tasks.Count;
        }
    }

    public ObservableCollection<PrototypeMessage> ChatMessages
    {
        get
        {
            return SelectedTask?.Conversation ?? SelectedProject.Conversation;
        }
    }

    public string ChatTitle
    {
        get
        {
            return SelectedTask is { } task ? $"Task {task.Reference} conversation" : $"{SelectedProject.Name} chat";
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
        OpenTasks();
        SelectedIssue = value.Issues.FirstOrDefault();
        Notice = "";
    }

    partial void OnSelectedTaskChanged(PrototypeTask? value)
    {
        _lastRequest = "";
        ChatInput = "";
        SuggestedDependency = null;
        if (value is not null)
        {
            Page = PrototypePage.Task;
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
        SelectedTask = null;
        Page = PrototypePage.Tasks;
        Filter = "All tasks";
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
        var response = SelectedTask is null
            ? "I can turn this request into a task. Review the scope and eligibility before assigning it to an agent."
            : "I have recorded your feedback. A blocking follow-up can be added to this task's dependencies before the next agent run.";
        ChatMessages.Add(new PrototypeMessage("Prototype response", response));
        ChatInput = "";
    }

    [RelayCommand]
    private void CreateFromChat()
    {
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
            task = new(issue.Number, issue.Title, issue.Body);
            SelectedProject.Tasks.Add(task);
        }

        Filter = "All tasks";
        SelectedTask = task;
        OnPropertyChanged(nameof(TaskCount));
        OnPropertyChanged(nameof(DisplayedTasks));
        Notice = $"Prototype: {task.Reference} is in the task backlog.";
    }

    [RelayCommand]
    private void SaveSettings()
    {
        Notice = $"Prototype: settings for {SelectedProject.Name} were updated for this session.";
    }

    private PrototypeTask AddTask(string title, string objective)
    {
        var number = SelectedProject.Tasks.Select(task => task.Number).Concat(SelectedProject.Issues.Select(issue => issue.Number))
            .DefaultIfEmpty().Max() + 1;
        var task = new PrototypeTask(number, title, objective);
        Filter = "All tasks";
        SelectedProject.Tasks.Add(task);
        SelectedTask = task;
        OnPropertyChanged(nameof(TaskCount));
        OnPropertyChanged(nameof(DisplayedTasks));
        return task;
    }
}