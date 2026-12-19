using System.ComponentModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeViewModel
{
    public bool ShowProjectTabs
    {
        get
        {
            return ShowProjectTools
                   && Page is PrototypePage.Issues or PrototypePage.Tasks or PrototypePage.Reviews or PrototypePage.ProjectSettings
                       or PrototypePage.ProjectSetup;
        }
    }

    public int ProjectTabIndex
    {
        get
        {
            return Page switch
            {
                PrototypePage.Issues => 0,
                PrototypePage.Reviews or PrototypePage.Review => 2,
                PrototypePage.ProjectSettings => 3,
                PrototypePage.ProjectSetup => 4,
                _ => 1,
            };
        }

        set
        {
            if (!ShowProjectTabs || value == ProjectTabIndex)
            {
                return;
            }

            switch (value)
            {
                case 0:
                    OpenIssues();
                    break;

                case 1:
                    Page = PrototypePage.Tasks;
                    break;

                case 2:
                    OpenReviews();
                    break;

                case 3:
                    OpenSettings();
                    break;

                case 4:
                    OpenProjectSetup();
                    break;
            }
        }
    }

    public bool ShowIssues
    {
        get
        {
            return Page == PrototypePage.Issues;
        }
    }

    public bool ShowProjectSettings
    {
        get
        {
            return Page == PrototypePage.ProjectSettings;
        }
    }

    public bool ShowProjectSetup
    {
        get
        {
            return Page == PrototypePage.ProjectSetup;
        }
    }

    [RelayCommand]
    private void OpenProjectSetup()
    {
        SelectedTask = null;
        SelectedReview = null;
        Page = PrototypePage.ProjectSetup;
    }

    [RelayCommand]
    private void StartProjectSetup()
    {
        var setup = SelectedProject.Setup;
        if (setup.State is "Collecting" or "Awaiting approval")
        {
            return;
        }

        setup.NextQuestion = 0;
        setup.State = "Collecting";
        foreach (var question in setup.Questions)
        {
            question.Answer = "Awaiting discussion";
        }

        ChatMessages.Add(new("Architect", "I inspected the sample repository. Let's confirm the engineering requirements."));
        ChatMessages.Add(new("Architect", setup.Questions[0].Prompt));
        FocusChatRequested?.Invoke(this, EventArgs.Empty);
    }

    private bool ContinueProjectSetup(string answer)
    {
        var project = SelectedProject;
        var setup = project.Setup;
        if (!ShowProjectSetup || setup.State != "Collecting")
        {
            return false;
        }

        setup.Questions[setup.NextQuestion].Answer = answer;
        setup.NextQuestion++;
        if (setup.NextQuestion < setup.Questions.Count)
        {
            ChatMessages.Add(new("Architect", setup.Questions[setup.NextQuestion].Prompt));
            return true;
        }

        setup.State = "Awaiting approval";
        AddPendingDecision(project.Conversation, "Architect",
            "Prototype: prepared repository documents and verification script based on our discussion. Review the Setup tab.",
            "Approve setup", () =>
            {
                project.Guidance.Coding = setup.Questions[0].Answer;
                project.Guidance.Architecture = setup.Questions[1].Answer;
                project.Guidance.Verification = setup.Questions[2].Answer;
                project.Guidance.Commits = setup.Questions[4].Answer;
                setup.State = "Ready";
                project.Conversation.Add(new("DevAgents", "Prototype: repository guidance approved and setup completed."));
                return true;
            });
        return true;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayedIssues))]
    public partial bool MatchingIssuesOnly { get; set; } = true;

    public IReadOnlyList<PrototypeIssue> DisplayedIssues
    {
        get
        {
            return SelectedProject is null
                ? [] : SelectedProject.Issues.Where(issue => !MatchingIssuesOnly || issue.MatchesPolicy)
                    .OrderByDescending(issue => issue.Number).ToArray();
        }
    }

    [RelayCommand]
    private void OpenIssues()
    {
        SelectedTask = null;
        SelectedReview = null;
        Page = PrototypePage.Issues;
        RefreshIssueIntake();
        ApplyIssueAutomation(SelectedProject);
    }

    public IReadOnlyList<string> PreparationModes { get; } = ["One Task per Issue", "Split into Tasks", "Combine into one Task",];

    [ObservableProperty]
    public partial string PreparationMode { get; set; } = "One Task per Issue";

    [RelayCommand]
    private void PrepareSelectedIssues()
    {
        if (SelectedProject.Setup.State != "Ready")
        {
            Notice = "Complete repository setup before preparing Tasks.";
            return;
        }

        var selected = SelectedProject.Issues.Where(issue => issue.IsSelected && issue.CanSelect).ToArray();
        if (selected.Length == 0)
        {
            Notice = "Select matching issues to prepare and queue tasks.";
            return;
        }

        switch (PreparationMode)
        {
            case "Combine into one Task":
                PrepareCombinedTask(SelectedProject, selected);
                break;

            case "Split into Tasks":
                foreach (var issue in selected)
                {
                    PrepareSplitTasks(SelectedProject, issue);
                }

                break;

            default:
                foreach (var issue in selected)
                {
                    PrepareIssueTask(SelectedProject, issue);
                }

                break;
        }

        foreach (var issue in selected)
        {
            issue.IsSelected = false;
        }

        Notice = $"Prototype: {selected.Count(issue => issue.HasTask)} of {selected.Length} selected issues have linked Tasks.";
        RefreshScope();
    }

    [RelayCommand]
    private void OpenIssueTask(PrototypeTaskIssueLink link)
    {
        OpenActiveTask(link.Task);
    }

    private static bool MatchesIssuePolicy(PrototypeProject project, PrototypeIssue issue)
    {
        return (project.TaskLabel.Length == 0 || project.TaskLabel == issue.Label)
               && (project.TaskMilestone.Length == 0 || project.TaskMilestone == issue.Milestone)
               && (project.ResolvedTaskAssignee.Length == 0 || project.ResolvedTaskAssignee == issue.Assignee);
    }

    private void RefreshIssueIntake()
    {
        if (SelectedProject is null)
        {
            return;
        }

        foreach (var issue in SelectedProject.Issues)
        {
            issue.MatchesPolicy = MatchesIssuePolicy(SelectedProject, issue);
            if (!issue.CanSelect)
            {
                issue.IsSelected = false;
            }
        }

        OnPropertyChanged(nameof(DisplayedIssues));
    }

    private void OnProjectIntakeSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(PrototypeProject.TaskLabel) or nameof(PrototypeProject.TaskMilestone)
            or nameof(PrototypeProject.TaskAssignee) or nameof(PrototypeProject.AutoPrepareIssues)
            or nameof(PrototypeProject.AutoQueueLabel)))
        {
            return;
        }

        RefreshIssueIntake();
        ApplyIssueAutomation(SelectedProject);
    }

    private void ApplyIssueAutomation(PrototypeProject project)
    {
        if (!project.AutoPrepareIssues || project.Setup.State != "Ready")
        {
            return;
        }

        var issues = project.Issues.Where(issue => !issue.HasTask && issue.IntakeState == "Available"
            && MatchesIssuePolicy(project, issue)
            && (project.AutoQueueLabel.Length == 0 || issue.Label == project.AutoQueueLabel)).ToArray();
        foreach (var issue in issues)
        {
            PrepareIssueTask(project, issue);
        }

        RefreshScope();
    }

    private static PrototypeTask? PrepareIssueTask(PrototypeProject project, PrototypeIssue issue)
    {
        if (issue.HasTask || !MatchesIssuePolicy(project, issue) || project.Setup.State != "Ready")
        {
            return issue.TaskLinks.FirstOrDefault()?.Task;
        }

        issue.IntakeState = "Preparing";
        issue.IsSelected = false;
        var definition = issue.PreparedDefinition;
        if (definition?.IsCompleteFor(issue.SourceRevision) != true)
        {
            issue.IntakeState = "Needs input";
            project.Conversation.Add(new("Planner", $"{issue.Reference}: more evidence is needed to define acceptance criteria."));
            return null;
        }

        return CreatePreparedTask(project, issue.Title, definition, [issue,]);
    }

    private static PrototypeTask CreatePreparedTask(PrototypeProject project, string title, PrototypeTaskDefinition definition,
        PrototypeIssue[] sources, string dependency = "None")
    {
        var number = project.Tasks.Select(task => task.Number).DefaultIfEmpty().Max() + 1;
        var task = new PrototypeTask(number, title, definition.Objective)
        {
            ProjectName = project.Name, ProjectRemote = project.Remote, Definition = definition,
            State = dependency == "None" ? "Ready" : "Blocked", Dependency = dependency,
            IsInvestigation = definition.Kind == "Investigation",
            Activity = "Task definition prepared by the Planner and validated by the harness. Queued for execution.",
        };
        foreach (var issue in sources)
        {
            var coverage = sources.Length > 1 ? issue.PreparedDefinition!.AcceptanceCriteria : definition.AcceptanceCriteria;
            issue.Link(task, string.Join(" ", coverage));
            issue.IntakeState = "Converted";
        }

        project.Tasks.Add(task);
        project.Conversation.Add(new("Planner", $"{task.Reference}: prepared for {task.SourceIssueSummary}. {definition.Objective}"));
        task.Conversation.Add(new("Planner", $"Prepared task definition for {task.SourceIssueSummary}. {definition.Objective}"));
        return task;
    }

    private static void PrepareSplitTasks(PrototypeProject project, PrototypeIssue issue)
    {
        if (issue.HasTask || issue.PreparedDefinition is not { } definition || !definition.IsCompleteFor(issue.SourceRevision))
        {
            return;
        }

        if (definition.AcceptanceCriteria.Count < 2)
        {
            PrepareIssueTask(project, issue);
            return;
        }

        var first = definition with
        {
            Objective = $"Deliver the first independently verifiable requirement: {definition.AcceptanceCriteria[0]}",
            Scope = definition.AcceptanceCriteria[0], AcceptanceCriteria = [definition.AcceptanceCriteria[0],],
        };
        var second = definition with
        {
            Objective = $"Complete the remaining acceptance requirements for {issue.Title}.",
            Scope = string.Join(" ", definition.AcceptanceCriteria.Skip(1)),
            AcceptanceCriteria = definition.AcceptanceCriteria.Skip(1).ToArray(),
        };
        var prerequisite = CreatePreparedTask(project, $"{issue.Title} · initial delivery", first, [issue,]);
        CreatePreparedTask(project, $"{issue.Title} · follow-up delivery", second, [issue,], $"{prerequisite.Reference} · First delivery");
    }

    private static void PrepareCombinedTask(PrototypeProject project, PrototypeIssue[] issues)
    {
        if (issues.Length < 2
            || issues.Any(issue => issue.HasTask || issue.PreparedDefinition?.IsCompleteFor(issue.SourceRevision) != true))
        {
            project.Conversation.Add(new("Planner", "Select two or more unprepared related issues with complete acceptance requirements."));
            return;
        }

        var definitions = issues.Select(issue => issue.PreparedDefinition!).ToArray();
        var combined = new PrototypeTaskDefinition("Development", string.Join(" ", definitions.Select(definition => definition.Objective)),
            string.Join(" ", definitions.Select(definition => definition.Scope)),
            string.Join(" ", definitions.Select(definition => definition.Constraints)),
            definitions.SelectMany(definition => definition.AcceptanceCriteria).Distinct().ToArray(),
            "One reviewed delivery covering every linked acceptance requirement.",
            string.Join(" / ", issues.Select(issue => issue.SourceRevision)));
        CreatePreparedTask(project, $"Shared delivery for {string.Join(", ", issues.Select(issue => issue.Reference))}", combined, issues);
    }
}