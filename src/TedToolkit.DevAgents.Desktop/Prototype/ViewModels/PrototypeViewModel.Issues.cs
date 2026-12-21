// -----------------------------------------------------------------------
// <copyright file="PrototypeViewModel.Issues.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using TedToolkit.DevAgents.Desktop.Prototype.Models;

namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

internal sealed partial class PrototypeViewModel
{
    private readonly HashSet<PrototypeIssue> _observedIssues = [];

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

        var initial = setup.State == "Not started";
        setup.NextQuestion = 0;
        setup.State = "Collecting";
        foreach (var question in setup.Questions)
        {
            question.Answer = "Awaiting discussion";
        }

        var introduction = initial
            ? "Let's establish this repository's initial engineering requirements and verification workflow."
            : "I inspected the sample repository. Let's confirm the engineering requirements.";
        ChatMessages.Add(new("Architect", introduction));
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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QueuePreparedTasks))]
    public partial string PreparationMode { get; set; } = "Prepare & queue";

    public bool QueuePreparedTasks
    {
        get
        {
            return PreparationMode == "Prepare & queue";
        }
    }

    public string IssueSelectionSummary
    {
        get
        {
            return $"{SelectedIssueCount} selected";
        }
    }

    public bool CanPrepareSelectedIssues
    {
        get
        {
            return SelectedIssueCount > 0 && SelectedProject.Setup.State == "Ready";
        }
    }

    private int SelectedIssueCount
    {
        get
        {
            return SelectedProject?.Issues.Count(issue => issue.IsSelected && issue.CanSelect) ?? 0;
        }
    }

    [RelayCommand]
    private void SelectPreparationMode(string mode)
    {
        PreparationMode = mode;
    }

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

        var prepared = PrepareIssueBatch(SelectedProject, selected, QueuePreparedTasks);
        var covered = selected.Count(issue => issue.HasTask);
        Notice = $"Prototype: {prepared} Tasks prepared, covering {covered} of {selected.Length} selected Issues.";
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

        ObserveIssueSelection();
        OnPropertyChanged(nameof(DisplayedIssues));
    }

    private void ObserveIssueSelection()
    {
        foreach (var issue in _observedIssues.Except(SelectedProject.Issues).ToArray())
        {
            issue.PropertyChanged -= OnIssueSelectionChanged;
            _observedIssues.Remove(issue);
        }

        foreach (var issue in SelectedProject.Issues)
        {
            if (_observedIssues.Add(issue))
            {
                issue.PropertyChanged += OnIssueSelectionChanged;
            }
        }

        RefreshIssueSelection();
    }

    private void OnIssueSelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(PrototypeIssue.IsSelected) or nameof(PrototypeIssue.CanSelect)))
        {
            return;
        }

        RefreshIssueSelection();
    }

    private void RefreshIssueSelection()
    {
        OnPropertyChanged(nameof(IssueSelectionSummary));
        OnPropertyChanged(nameof(CanPrepareSelectedIssues));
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
        PrepareIssueBatch(project, issues, true);
        RefreshScope();
    }

    private static PrototypeTask? PrepareIssueTask(PrototypeProject project, PrototypeIssue issue)
    {
        if (issue.HasTask || !MatchesIssuePolicy(project, issue) || project.Setup.State != "Ready")
        {
            return issue.TaskLinks.FirstOrDefault()?.Task;
        }

        PrepareIssueBatch(project, [issue,], true);
        return issue.TaskLinks.FirstOrDefault()?.Task;
    }

    private static int PrepareIssueBatch(PrototypeProject project, PrototypeIssue[] issues, bool queue)
    {
        var count = project.Tasks.Count;
        var valid = new List<PrototypeIssue>();
        foreach (var issue in issues.Where(issue => !issue.HasTask && MatchesIssuePolicy(project, issue)))
        {
            issue.IntakeState = "Preparing";
            issue.IsSelected = false;
            if (issue.PreparedDefinition?.IsCompleteFor(issue.SourceRevision) != true
                || issue.SplitDefinitions.Any(definition => !definition.IsCompleteFor(issue.SourceRevision)))
            {
                issue.IntakeState = "Needs input";
                project.Conversation.Add(new("Planner", $"{issue.Reference}: more evidence is needed to define acceptance criteria."));
                continue;
            }

            valid.Add(issue);
        }

        // The real Planner determines semantic relationships; the prototype replays defined example outcomes.
        foreach (var group in valid.GroupBy(issue => issue.PreparationGroup.Length == 0 ? issue.Reference : issue.PreparationGroup))
        {
            var sources = group.ToArray();
            if (sources.Length > 1)
            {
                var references = string.Join(", ", sources.Select(issue => issue.Reference));
                project.Conversation.Add(new("Planner", $"I grouped {references} into one delivery: {group.Key}."));
                PrepareCombinedTask(project, sources, queue);
                continue;
            }

            var issue = sources[0];
            if (issue.SplitDefinitions.Count > 0)
            {
                project.Conversation.Add(new("Planner",
                    $"{issue.Reference} has {issue.SplitDefinitions.Count} independent deliveries. I will preserve their prerequisites."));
                PrepareSplitTasks(project, issue, queue);
            }
            else
            {
                CreatePreparedTask(project, issue.Title, issue.PreparedDefinition!, [issue,], queue);
            }
        }

        return project.Tasks.Count - count;
    }

    private static PrototypeTask CreatePreparedTask(PrototypeProject project, string title, PrototypeTaskDefinition definition,
        PrototypeIssue[] sources, bool queue, string dependency = "None")
    {
        var number = project.Tasks.Select(task => task.Number).DefaultIfEmpty().Max() + 1;
        var state = dependency == "None" ? "Ready" : "Blocked";
        var task = new PrototypeTask(number, title, definition.Objective)
        {
            ProjectName = project.Name,
            ProjectRemote = project.Remote,
            Definition = definition,
            State = queue ? state : "Backlog",
            Dependency = dependency,
            IsInvestigation = definition.Kind == "Investigation",
            Activity = queue ? "Task definition validated and queued for execution." : "Task definition prepared for owner review.",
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

    private static void PrepareSplitTasks(PrototypeProject project, PrototypeIssue issue, bool queue)
    {
        var dependency = "None";
        foreach (var definition in issue.SplitDefinitions)
        {
            var task = CreatePreparedTask(project, definition.Objective, definition, [issue,], queue, dependency);
            dependency = $"{task.Reference} · {task.Title}";
        }
    }

    private static void PrepareCombinedTask(PrototypeProject project, PrototypeIssue[] issues, bool queue)
    {
        var definitions = issues.Select(issue => issue.PreparedDefinition!).ToArray();
        var combined = new PrototypeTaskDefinition(definitions[0].Kind,
            string.Join(" ", definitions.Select(definition => definition.Objective)),
            string.Join(" ", definitions.Select(definition => definition.Scope)),
            string.Join(" ", definitions.Select(definition => definition.Constraints)),
            definitions.SelectMany(definition => definition.AcceptanceCriteria).Distinct().ToArray(),
            "One reviewed delivery covering every linked acceptance requirement.",
            string.Join(" / ", issues.Select(issue => issue.SourceRevision)));
        CreatePreparedTask(project, issues[0].PreparationGroup, combined, issues, queue);
    }
}