// -----------------------------------------------------------------------
// <copyright file="SampleProject.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;

namespace DevAgents.Samples;

internal sealed partial record SampleProject(WorkspaceProjectPreview Preview, TaskProjectView Tasks)
{
    internal const string REVISION = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [JsonConverter(typeof(JsonStringEnumConverter<Scenario>))]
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

        Trial = 10,
    }

    private sealed record Example(string Title, string Outcome, Scenario State, string? Note = null);

    private sealed record ProjectFile(int Id, string Name, string Area, Example[] Examples);

    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
    [JsonSerializable(typeof(ProjectFile))]
    private sealed partial class SampleJsonContext : JsonSerializerContext;

    public static IReadOnlyList<SampleProject> Load(ProviderConnection account, string directory, DateTimeOffset? observedAt = null)
    {
        var now = observedAt ?? DateTimeOffset.UtcNow;
        var projects = new List<SampleProject>();
        var ids = new HashSet<int>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(directory, "*.json"))
        {
            var data = JsonSerializer.Deserialize(File.ReadAllText(file), SampleJsonContext.Default.ProjectFile);
            if (data is null || data.Id <= 0 || !ids.Add(data.Id) || string.IsNullOrWhiteSpace(data.Area)
                || data.Name?.Split('/') is not [var group, var name,] || !ValidName(group) || !ValidName(name) || !names.Add(name)
                || data.Examples is not { Length: > 0, } || data.Examples.Any(item => item is null || !Enum.IsDefined(item.State)
                    || string.IsNullOrWhiteSpace(item.Title) || string.IsNullOrWhiteSpace(item.Outcome)
                    || (item.State == Scenario.Confirm && string.IsNullOrWhiteSpace(item.Note)))
                || data.Examples[0].State == Scenario.Blocked)
            {
                throw new InvalidDataException($"Invalid sample project in {file}.");
            }

            projects.Add(Create(account, now, data.Id, data.Name, data.Area, data.Examples));
        }

        return projects.Count > 0
            ? projects.OrderBy(item => item.Preview.Project.Registration.Identity.RepositoryId).ToArray()
            : throw new InvalidDataException($"No sample projects in {directory}.");
    }

    private static bool ValidName(string name)
    {
        return name.Length > 0 && name.All(value => char.IsAsciiLetterOrDigit(value) || value is '-' or '_');
    }

    private static SampleProject Create(ProviderConnection account, in DateTimeOffset now, int id, string name, string area,
        params Example[] examples)
    {
        var identity = new RepositoryIdentity(account.Provider, account.ApiBaseUri, id);
        var repo = new Uri($"https://example.invalid/{name}/");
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
            var owner = index == examples.Length - 1 && example.State != Scenario.Trial ? teammate : me;
            var body = $"## {area}\n\n{example.Outcome}\n\n## Acceptance criteria\n\n- [ ] {example.Title}."
                + "\n- [ ] Verify the change after reopening the project.";
            var native = new NativeIssue((id * 1000) + number, number, example.Title, body, new Uri(repo, $"issues/{number}"),
                "open", null, [owner,], [label,], milestone, updated, teammate)
            {
                IssueType = label == bug ? "Bug" : "Feature",
                CreatedAt = updated.AddDays(-index - 1),
            };
            var issue = new ObservedIssue(native, IssueIntake.Revision(native, id), true);
            issues.Add(issue);
            var comment = new NativeIssueComment(number, teammate, example.Note ?? $"Please verify this in {area} before release.",
                updated, updated);
            managed.Add(new(index + 1, [issue,], [], Discussion: new(issue.Reference, [comment,], issue.Revision, null, teammate)));
            tasks.Add(CreateTask(index + 1, issue, example, area, updated));
        }

        // Leave two Issues unprepared in Notebook so both individual and merged preparation can be exercised.
        if (examples.Any(example => example.State == Scenario.Trial))
        {
            foreach (var (number, title, body) in new[]
            {
                (101, "Skip blank note titles", "Get-ItemTitles should omit null, empty and whitespace-only titles. Keep input order."),
                (102, "Trim note titles", "Get-ItemTitles should remove surrounding spaces and preserve spaces inside a title."),
            })
            {
                var native = new NativeIssue((id * 1000) + number, number, title, body, new Uri(repo, $"issues/{number}"),
                    "open", null, [me,], [feature,], milestone, now, teammate)
                { IssueType = "Feature", CreatedAt = now, };
                var issue = new ObservedIssue(native, IssueIntake.Revision(native, id), true);
                issues.Add(issue);
                managed.Add(new(managed.Count + 1, [issue,], [], Discussion: new(issue.Reference, [], issue.Revision, null, teammate)));
            }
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
            ["src/Items.ps1", "tests/Items.Tests.ps1",], ["Keep the existing item order and work offline.",],
            [new("AC-1", example.Outcome, "Run pwsh -NoProfile -File build/verify.ps1."),], "main", REVISION,
            [new(source.Reference, [new("R-1", ["AC-1",]),]),],
            state == Scenario.Blocked ? [new(1, null, "Finish the prerequisite implementation.", "main"),] : [],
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
            WorkflowRevisions: Workflow(example, at),
            DeliveryApprovalRequired: state == Scenario.Trial ? true : null);
        var status = state switch
        {
            Scenario.Backlog => PreparedTaskStatus.Backlog,
            Scenario.Blocked => PreparedTaskStatus.Blocked,
            Scenario.Paused => PreparedTaskStatus.Paused,
            Scenario.Confirm => PreparedTaskStatus.NeedsConfirmation,
            Scenario.Cancelled => PreparedTaskStatus.Cancelled,
            Scenario.Done => PreparedTaskStatus.Done,
            Scenario.Trial => PreparedTaskStatus.Delivering,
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