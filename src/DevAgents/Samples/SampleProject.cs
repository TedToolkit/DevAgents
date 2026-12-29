// -----------------------------------------------------------------------
// <copyright file="SampleProject.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Samples;

internal sealed record SampleProject(WorkspaceProjectPreview Preview, TaskProjectView Tasks)
{
    public string DescribeForChat()
    {
        var lines = new List<string>() { $"Project {Preview.Project.Registration.LastKnownFullName}", };
        foreach (var managed in Preview.ManagedIssues)
        {
            var issue = managed.Observations[^1].Issue;
            lines.Add($"Issue #{managed.Id} (native #{issue.Number}) {issue.Title} — {issue.Body}");
        }

        foreach (var row in Tasks.Tasks)
        {
            var status = row.Status == PreparedTaskStatus.Ready && row.Task.WorkflowRevisions is { Count: > 0, } workflows
                ? workflows[^1].Stages[^1].Attempts[^1].State.ToString()
                : row.Status.ToString();
            lines.Add($"Task &{row.Task.Id} {row.Task.Current.Title} — {status} {row.Blocker}");
        }

        foreach (var review in Preview.Project.Reviews?.Reviews ?? [])
        {
            var id = Preview.Reviews.Single(item => item.NativeId == review.PullRequest.Id).Id;
            lines.Add($"Review !{id} (native #{review.PullRequest.Number}) {review.PullRequest.Title}");
        }

        return string.Join("\n", lines);
    }

    private enum Scenario
    {
        Backlog = 0,

        Queued = 1,

        Running = 2,

        Blocked = 3,

        Paused = 4,

        Confirm = 5,

        NeedsInput = 6,

        Failed = 7,

        Done = 8,

        Cancelled = 9,
    }

    private sealed record Example(string Title, string Outcome, Scenario State, string? Note = null);

    public static IReadOnlyList<SampleProject> CreateCatalog(ProviderConnection account, in DateTimeOffset now)
    {
        return
        [
            Create(account, now, 1, "Sample/Notebook", "Editor",
                new("Keep the selected note visible", "Restore focus to the edited note after saving.", Scenario.Running),
                new("Navigate notes with the keyboard", "Move between notes without losing the current selection.", Scenario.Blocked),
                new("Recover a draft after a crash", "Restore unsaved text when the notebook reopens.", Scenario.Failed,
                    "The recovery test restored the title but lost the last paragraph."),
                new("Choose a default export format", "Remember the last format used for export.", Scenario.Confirm,
                    "Should the first export use Markdown or plain text?"),
                new("Preview Markdown tables", "Align columns and preserve inline links in preview.", Scenario.Backlog),
                new("Count words in the selection", "Update the count when the selection changes.", Scenario.Done)),
            Create(account, now, 2, "Sample/Calendar", "Scheduling",
                new("Show meetings in the local time zone", "Keep the meeting instant fixed when changing zones.", Scenario.Queued),
                new("Move recurring events across time zones", "Preserve local start times across daylight saving.", Scenario.Blocked),
                new("Hide declined invitations", "Remove declined meetings from the agenda by default.", Scenario.Paused),
                new("Resolve calendar conflicts", "Explain overlapping events before importing a calendar.", Scenario.NeedsInput,
                    "Two events have the same identifier. Which calendar should take priority?"),
                new("Add a compact week view", "Fit all seven days on a narrow display.", Scenario.Running),
                new("Replace the month grid with a timeline", "Show a chronological list of upcoming events.", Scenario.Cancelled)),
            Create(account, now, 3, "Studio/Maps", "Route planner",
                new("Download routes for offline use", "Open a saved route without a network connection.", Scenario.Running),
                new("Resume interrupted map downloads", "Continue from the last completed tile.", Scenario.Blocked),
                new("Improve contrast on night routes", "Keep turn markers visible against dark roads.", Scenario.Queued),
                new("Display elevation profiles", "Plot altitude along a selected trail.", Scenario.Backlog),
                new("Set a map cache limit", "Evict old tiles when the cache reaches its limit.", Scenario.Confirm,
                    "Should pinned routes count toward the storage limit?"),
                new("Label trail distances", "Use the distance unit selected in preferences.", Scenario.Done)),
            Create(account, now, 4, "Studio/Photos", "Photo library",
                new("Group duplicate photos", "Show identical files together during import.", Scenario.Paused),
                new("Select the sharpest image in each group", "Keep the best original in a duplicate group.", Scenario.Blocked),
                new("Preserve capture dates on export", "Keep the original timestamp in exported photos.", Scenario.Failed,
                    "The JPEG round trip converted local time to UTC twice."),
                new("Filter the gallery by camera", "Show pictures from a selected camera model.", Scenario.Queued),
                new("Restore removed albums", "Recover an album without copying its photos.", Scenario.NeedsInput,
                    "An album with this name already exists. Merge the albums or keep both?"),
                new("Add a square crop preset", "Center the initial crop on the subject.", Scenario.Backlog)),
        ];
    }

    private static SampleProject Create(ProviderConnection account, in DateTimeOffset now, int id, string name, string area,
        params Example[] examples)
    {
        var identity = new RepositoryIdentity(account.Provider, account.ApiBaseUri, id);
        var repo = new Uri(account.ApiBaseUri, $"{name}/");
        var me = new NativeAccount(account.AccountId, account.LastKnownLogin);
        var teammate = new NativeAccount(2, "sam");
        var registration = new ProjectRegistration(identity, account.Id, id, name, "main", name.Split('/')[1], "origin",
            null, new(AssigneeMode.Any, null, [], null), 300, account.AccountId)
        { ProjectStateId = Guid.NewGuid(), };
        var feature = new NativeLabel(1, "feature", "2563EB");
        var bug = new NativeLabel(2, "bug", "DC2626");
        var design = new NativeLabel(3, "design", "9333EA");
        var milestone = new NativeMilestone(id, 1, "1.0", "open");
        var choices = new IssueChoices([me, teammate,], [feature, bug, design,], [milestone,]);
        var issues = new List<ObservedIssue>();
        var managed = new List<ManagedIssue>();
        var tasks = new List<TaskOverview>();
        for (var index = 0; index < examples.Length; index++)
        {
            var example = examples[index];
            var number = (10 * id) + index + 1;
            var updated = now.AddHours((-index * 5) - id);
            var label = example.State switch
            {
                Scenario.Failed => bug,
                Scenario.Confirm or Scenario.NeedsInput => design,
                _ => feature,
            };
            var owner = index == examples.Length - 1 ? teammate : me;
            var body = $"## {area}\n\n{example.Outcome}\n\n## Acceptance criteria\n\n- [ ] {example.Title}."
                + "\n- [ ] Verify the change after reopening the project.";
            var native = new NativeIssue((id * 1000) + number, number, example.Title, body, new Uri(repo, $"issues/{number}"),
                "open", null, [owner,], [label,], milestone, updated, teammate)
            {
                IssueType = label == bug ? "Bug" : "Feature",
                CreatedAt = updated.AddDays(-index - 1),
            };
            var issue = new ObservedIssue(native, $"sample-{number}", true);
            issues.Add(issue);
            var comment = new NativeIssueComment(number, teammate, example.Note ?? $"Please verify this in {area} before release.",
                updated, updated);
            managed.Add(new(index + 1, [issue,], [], Discussion: new(issue.Reference, [comment,], issue.Revision, null, teammate)));
            tasks.Add(CreateTask(index + 1, issue, example, area, updated));
        }

        var reviewNumber = (10 * id) + 9;
        var review = new NativePullRequest((id * 1000) + 99, reviewNumber, $"Improve keyboard navigation in {area}",
            $"Check tab order and focus after reopening {area}.", new Uri(repo, $"pull/{reviewNumber}"), "open",
            "feature/keyboard-navigation", "main", new string((char)('a' + id), 40), id % 2 == 0,
            [me,], [teammate,], [design,], milestone, now.AddHours(-id), teammate);
        var observed = new ObservedReview(review, review.HeadSha!);
        var project = new ProjectObservation(registration, null, new(IssueSyncState.Fresh, issues, choices, now, now, null, null), null)
        { Reviews = new(IssueSyncState.Fresh, [observed,], now, now, null, null), };
        var preview = new WorkspaceProjectPreview(project, managed, tasks.Select(item => item.Task).ToArray(),
            [new(1, review.Id, review.Number, review.Url, [observed.Revision,]),]);
        return new(preview, new(tasks, [], issues, []));
    }

    private static TaskOverview CreateTask(int id, ObservedIssue source, Example example, string area, in DateTimeOffset at)
    {
        var state = example.State;
        var definition = new TaskDefinition(1, "development", example.Title, example.Outcome, $"Update {area} for the 1.0 milestone.",
            [area,], ["Preserve existing keyboard shortcuts.",],
            [new("AC-1", example.Outcome, "Repeat the interaction after reopening the project."),], "main", "sample",
            [new(source.Reference, [new("R-1", ["AC-1",]),]),],
            state == Scenario.Blocked ? [new(1, null, "Finish the prerequisite implementation."),] : [],
            $"An updated {area} with regression coverage.",
            ConfirmationItems: state == Scenario.Confirm
                ? [new(example.Note!, AffectedArea: area, SourceIssueId: source.Issue.Id),] : null);
        var task = new PreparedTask(id, [definition,], state is Scenario.Backlog or Scenario.Confirm ? null : id,
            ControlHistory: state switch
            {
                Scenario.Paused => [new(TaskControlAction.Pause, at, 1),],
                Scenario.Cancelled => [new(TaskControlAction.Cancel, at, 1),],
                _ => [],
            },
            WorkflowRevisions: Workflow(example, at));
        var status = state switch
        {
            Scenario.Backlog => PreparedTaskStatus.Backlog,
            Scenario.Blocked => PreparedTaskStatus.Blocked,
            Scenario.Paused => PreparedTaskStatus.Paused,
            Scenario.Confirm => PreparedTaskStatus.NeedsConfirmation,
            Scenario.Cancelled => PreparedTaskStatus.Cancelled,
            Scenario.Done => PreparedTaskStatus.Done,
            _ => PreparedTaskStatus.Ready,
        };

        // The Debug workspace owns these Tasks. The legacy IsSample flag excludes temporary rows from Task Chat.
        return new(task, status, state == Scenario.Blocked ? "Waiting for Task 1." : example.Note, IsRunning: state == Scenario.Running);
    }

    private static IReadOnlyList<TaskWorkflowRevision> Workflow(Example example, in DateTimeOffset at)
    {
        if (example.State is Scenario.Backlog or Scenario.Queued or Scenario.Blocked or Scenario.Confirm or Scenario.Cancelled)
        {
            return [];
        }

        var state = example.State switch
        {
            Scenario.Running => TaskWorkflowAttemptState.Running,
            Scenario.NeedsInput => TaskWorkflowAttemptState.NeedsInput,
            Scenario.Failed => TaskWorkflowAttemptState.Failed,
            Scenario.Paused => TaskWorkflowAttemptState.Interrupted,
            _ => TaskWorkflowAttemptState.Passed,
        };
        var plan = new TaskWorkflowAttempt(1, TaskWorkflowAttemptState.Passed, TaskWorkflowActor.Agent, at.AddMinutes(-15),
            at.AddMinutes(-12), null, example.Outcome, []);
        var work = new TaskWorkflowAttempt(1, state, TaskWorkflowActor.Agent, at.AddMinutes(-10),
            state == TaskWorkflowAttemptState.Running ? null : at, null, example.Note ?? example.Title, []);
        var stages = new List<TaskWorkflowStage>()
        {
            new(1, "Plan", TaskWorkflowStageKind.Planning, [plan,]),
            new(2, "Implementation", TaskWorkflowStageKind.Implementation, [work,]),
        };
        if (example.State == Scenario.Done)
        {
            stages.Add(new(3, "Delivery", TaskWorkflowStageKind.Delivery,
                [work with { Actor = TaskWorkflowActor.Harness, Summary = "Sample change integrated.", },]));
        }

        return [new(1, 1, stages, [], TaskWorkflowProfile.CodeTdd),];
    }
}