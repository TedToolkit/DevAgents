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
                   && Page is PrototypePage.Issues or PrototypePage.Tasks or PrototypePage.Reviews or PrototypePage.ProjectSettings;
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

    [RelayCommand]
    private void PrepareSelectedIssues()
    {
        var selected = SelectedProject.Issues.Where(issue => issue.IsSelected && issue.CanSelect).ToArray();
        if (selected.Length == 0)
        {
            Notice = "Select matching issues to prepare and queue tasks.";
            return;
        }

        foreach (var issue in selected)
        {
            PrepareIssueTask(SelectedProject, issue);
        }

        Notice = $"Prototype: prepared {selected.Count(issue => issue.HasTask)} of {selected.Length} selected issues.";
        RefreshScope();
    }

    [RelayCommand]
    private void OpenIssueTask(PrototypeIssue issue)
    {
        if (issue.Task is not { } task)
        {
            return;
        }

        OpenActiveTask(task);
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
        if (!project.AutoPrepareIssues)
        {
            return;
        }

        var issues = project.Issues.Where(issue => issue.Task is null && issue.IntakeState == "Available"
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
        if (issue.Task is not null || !MatchesIssuePolicy(project, issue))
        {
            return issue.Task;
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

        var task = new PrototypeTask(issue.Number, issue.Title, definition.Objective)
        {
            ProjectName = project.Name, ProjectRemote = project.Remote, IssueAuthor = issue.Author,
            IssueLabel = issue.Label, IssueMilestone = issue.Milestone, IssueAssignee = issue.Assignee,
            SourceIssue = issue, Definition = definition, State = "Ready", IsInvestigation = definition.Kind == "Investigation",
            Activity = "Task definition prepared by the Planner and validated by the harness. Queued for execution.",
        };
        issue.Task = task;
        issue.IntakeState = "Converted";
        project.Tasks.Add(task);
        project.Conversation.Add(new("Planner",
            $"{issue.Reference}: prepared a scoped Task Definition with {definition.AcceptanceCriteria.Count} acceptance checks."));
        project.Conversation.Add(new("DevAgents", $"{task.Reference}: prototype definition validated and queued."));
        task.Conversation.Add(new("Planner", $"Prepared task definition for {issue.Reference}. {definition.Objective}"));
        return task;
    }
}