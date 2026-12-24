// -----------------------------------------------------------------------
// <copyright file="TaskPreviewStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Security.Cryptography;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

/// <summary>Session-local illustrative Tasks for reviewing the Task contract and workflow presentation.</summary>
public sealed class TaskPreviewStore
{
    internal const string SAMPLE_NOTICE = "Sample preview. No agent has executed or verified this Task.";

    private readonly Dictionary<(Guid StateId, RepositoryIdentity Project), TaskProjectView> _projects = [];

    private readonly object _gate = new();

    internal TaskProjectView Read(in Guid stateId, RepositoryIdentity project)
    {
        lock (_gate)
        {
            return _projects.GetValueOrDefault((stateId, project)) ?? new([], [], [], []);
        }
    }

    internal TaskProjectView ReadForDisplay(in Guid stateId, RepositoryIdentity project, int admittedHighWater)
    {
        lock (_gate)
        {
            var view = Read(stateId, project);
            if (view.Tasks.Count == 0 || view.Tasks.All(item => item.Task.PreviewNumber > admittedHighWater))
            {
                return view;
            }

            var number = admittedHighWater;
            view = view with
            {
                Tasks = view.Tasks.Select(item => item with { Task = item.Task with { PreviewNumber = ++number, }, }).ToArray(),
            };
            _projects[(stateId, project)] = view;
            return view;
        }
    }

    internal TaskPreparation Generate(ProjectRegistration project, IReadOnlyList<ObservedIssue> sources, bool queue,
        int admittedHighWater, in DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrEmpty(project.LastKnownDefaultBranch);
        if (sources.Count == 0)
        {
            throw new ArgumentException("Select at least one Issue to prepare.", nameof(sources));
        }

        lock (_gate)
        {
            var previous = ReadForDisplay(project.ProjectStateId, project.Identity, admittedHighWater);
            var nextId = Math.Max(checked(admittedHighWater + 10000),
                previous.Tasks.Select(item => item.Task.Id).DefaultIfEmpty().Max());
            var nextPreview = Math.Max(admittedHighWater,
                previous.Tasks.Select(item => item.Task.PreviewNumber ?? 0).DefaultIfEmpty().Max());
            var tasks = new List<TaskOverview>();
            var inventories = new List<RequirementInventory>();
            foreach (var source in sources.DistinctBy(item => item.Reference))
            {
                var branch = IssueTargetBranch.Resolve(source.Issue, project.LastKnownDefaultBranch).Branch;
                var count = sources.Count == 1 ? RandomNumberGenerator.GetInt32(2, 4) : RandomNumberGenerator.GetInt32(1, 3);
                var examples = ChooseExamples(count);
                var firstId = nextId + 1;
                for (var index = 0; index < count; index++)
                {
                    var example = examples[index];
                    var id = ++nextId;
                    var criteria = new TaskCriterion[]
                    {
                        new("AC-1", example.Outcome, example.Proof),
                        new("AC-2", example.EdgeOutcome, example.EdgeProof),
                        new("AC-3", "Existing supported behavior remains stable.",
                            "Run the relevant regression suite on the delivery candidate.", TaskCriterionKind.Frame),
                    };
                    var requirements = criteria.Select(criterion => new SourceRequirement(
                        $"sample-{id}-{criterion.Id}", criterion.Outcome, branch, criterion.Kind)).ToArray();
                    inventories.Add(new(source.Reference, requirements));
                    var coverage = requirements.Zip(criteria, (requirement, criterion) =>
                        new TaskCoverage(requirement.Id, [criterion.Id,])).ToArray();
                    TaskPrerequisite[] prerequisites = index == 1
                        ? [new(firstId, null, examples[0].Outcome, branch),]
                        : [];
                    var definition = new TaskDefinition(1, "Development", $"[Sample] {example.Title}", example.Objective,
                        example.Context,
                        [example.Scope, "Add focused regression coverage for the affected behavior.",],
                        [example.Constraint,],
                        criteria, branch, "Preview — target commit not inspected", [new(source.Reference, coverage),], prerequisites,
                        example.Deliverable);
                    var task = new PreparedTask(id, [definition,], queue ? id : null,
                        ControlHistory: queue ? [new(TaskControlAction.Start, now, 1),] : null,
                        WorkflowRevisions: [Workflow(example, queue && index == 0 ? now : null),])
                    { PreviewNumber = ++nextPreview, };
                    TaskWorkflowValidation.Validate(task);
                    tasks.Add(Overview(task));
                }
            }

            var targets = tasks.Select(item => item.Task.Current.TargetBranch).Distinct().ToArray();
            var preparation = new TaskPreparation(Guid.NewGuid(), sources.Select(item => item.Reference).Distinct().ToArray(),
                string.Join(", ", targets), queue, PreparationStatus.Prepared, [], tasks.Select(item => item.Task.Id).ToArray(), [],
                "Locally generated examples for reviewing Task definitions and workflow stages.", SAMPLE_NOTICE, IsSample: true);
            var snapshots = previous.IssueSnapshots.Concat(sources).DistinctBy(item => item.Reference).ToArray();
            _projects[(project.ProjectStateId, project.Identity)] = new(
                [.. previous.Tasks, .. tasks,], [.. previous.Preparations, preparation,],
                snapshots, MergeInventories(previous.Inventories, inventories));
            return preparation;
        }
    }

    internal bool TryControl(in Guid stateId, RepositoryIdentity project, int id, TaskControlAction action, in DateTimeOffset now)
    {
        lock (_gate)
        {
            var view = Read(stateId, project);
            var current = view.Tasks.FirstOrDefault(item => item.Task.Id == id);
            if (current is null)
            {
                return false;
            }

            if (current.Task.LastControlAction == action)
            {
                return true;
            }

            var allowed = action switch
            {
                TaskControlAction.Start => current.CanQueue,
                TaskControlAction.Pause => current.CanPause,
                TaskControlAction.Cancel => current.CanCancel,
                _ => false,
            };
            if (!allowed)
            {
                throw new InvalidOperationException("The sample Task cannot perform this action in its current state.");
            }

            var task = current.Task with
            {
                QueueOrder = action == TaskControlAction.Start ? current.Task.QueueOrder ?? id : current.Task.QueueOrder,
                ControlHistory = [.. current.Task.ControlHistory ?? [], new(action, now, current.Task.Current.Revision),],
            };
            _projects[(stateId, project)] = view with
            {
                Tasks = view.Tasks.Select(item => item.Task.Id == id ? Overview(task) : item).ToArray(),
            };
            return true;
        }
    }

    internal bool TryEdit(in Guid stateId, RepositoryIdentity project, int id, int expectedRevision, TaskDefinitionEdit edit)
    {
        lock (_gate)
        {
            var view = Read(stateId, project);
            var current = view.Tasks.FirstOrDefault(item => item.Task.Id == id);
            if (current is null)
            {
                return false;
            }

            var definition = TaskDefinitionEditing.Apply(current.Task, expectedRevision, edit);
            if (!TaskDefinitionEditing.HasChanges(current.Task.Current, definition))
            {
                return true;
            }

            var task = current.Task with { Revisions = [.. current.Task.Revisions, definition,], };
            TaskWorkflowValidation.Validate(task);
            _projects[(stateId, project)] = view with
            {
                Tasks = view.Tasks.Select(item => item.Task.Id == id ? Overview(task) : item).ToArray(),
            };
            return true;
        }
    }

    internal static IReadOnlyList<RequirementInventory> MergeInventories(IReadOnlyList<RequirementInventory> first,
        IReadOnlyList<RequirementInventory> second)
    {
        return first.Concat(second).GroupBy(item => item.Source)
            .Select(group => new RequirementInventory(group.Key,
                group.SelectMany(item => item.Requirements).DistinctBy(item => item.Id).ToArray())).ToArray();
    }

    private static TaskOverview Overview(PreparedTask task)
    {
        return task.LastControlAction switch
        {
            TaskControlAction.Cancel => new(task, PreparedTaskStatus.Cancelled, SAMPLE_NOTICE, IsSample: true),
            TaskControlAction.Pause => new(task, PreparedTaskStatus.Paused, SAMPLE_NOTICE, CanQueue: true, CanCancel: true, IsSample: true),
            TaskControlAction.Start when task.Current.Prerequisites.Count > 0
                => new(task, PreparedTaskStatus.Blocked, SAMPLE_NOTICE + " Prerequisite evidence is pending.",
                    CanPause: true, CanCancel: true, IsSample: true),
            TaskControlAction.Start => new(task, PreparedTaskStatus.Ready, SAMPLE_NOTICE, CanPause: true, CanCancel: true, IsSample: true),
            _ => new(task, PreparedTaskStatus.Backlog, SAMPLE_NOTICE, CanQueue: true, CanCancel: true, IsSample: true),
        };
    }

    private static TaskWorkflowRevision Workflow(Example example, DateTimeOffset? waitingAt)
    {
        TaskWorkflowAttempt[] attempts = waitingAt is { } started
            ? [new(1, TaskWorkflowAttemptState.NeedsInput, TaskWorkflowActor.Human, started, started, null,
                "Sample: confirm the reproduction environment before continuing.", []),] : [];
        return new(1, 1,
            [new(1, "Plan", TaskWorkflowStageKind.Planning, attempts),
                new(2, "Acceptance · Red", TaskWorkflowStageKind.AcceptanceTest, []),
                new(3, "Acceptance · Verify", TaskWorkflowStageKind.Verification, []),
                new(4, "Review", TaskWorkflowStageKind.Review, []),
                new(5, "Deliver", TaskWorkflowStageKind.Delivery, []),],
            [new(1, "Slice 1 · Core behavior", example.Outcome, ["AC-1",], SliceStages(6)),
                new(2, "Slice 2 · Edge cases", example.EdgeOutcome, ["AC-2", "AC-3",], SliceStages(9)),]);
    }

    private static IReadOnlyList<TaskWorkflowStage> SliceStages(int firstId)
    {
        return [new(firstId, "Red · Regression test", TaskWorkflowStageKind.Test, []),
            new(firstId + 1, "Green · Code", TaskWorkflowStageKind.Implementation, []),
            new(firstId + 2, "Refactor", TaskWorkflowStageKind.Refactoring, []),];
    }

    private static Example[] ChooseExamples(int count)
    {
        var remaining = Examples.ToList();
        var chosen = new List<Example>();
        for (var index = 0; index < count; index++)
        {
            var selected = RandomNumberGenerator.GetInt32(remaining.Count);
            chosen.Add(remaining[selected]);
            remaining.RemoveAt(selected);
        }

        return chosen.ToArray();
    }

    private sealed record Example(string Title, string Objective, string Context, string Scope, string Outcome, string Proof,
        string EdgeOutcome, string EdgeProof, string Constraint, string Deliverable);

    private static IReadOnlyList<Example> Examples { get; } =
    [
        new("Fix tolerance in surface comparison", "Make comparison results consistent at the configured tolerance boundary.",
            "A comparison can return different results for equivalent inputs close to the boundary.",
            "Update the affected comparison routine and its focused tests.",
            "Values within the tolerance compare equal consistently.", "Parameterized tests at zero and within tolerance.",
            "Values immediately outside the tolerance compare unequal.", "Boundary tests on both sides of the threshold.",
            "Preserve the public tolerance units and configured default threshold.",
            "Updated comparison routine and a parameterized boundary regression suite."),
        new("Improve semantic navigation diagnostics", "Return an actionable diagnostic for unsuccessful navigation requests.",
            "A failed navigation request currently leaves the caller without sufficient context to retry.",
            "Update the result mapping for failed navigation and empty matches.",
            "A failed request identifies the affected symbol and reason.", "Integration test using a missing symbol.",
            "An empty result remains valid and does not throw.", "Focused regression test for an empty workspace.",
            "Preserve the existing navigation result contract and valid empty responses.",
            "Updated diagnostic mapping with integration tests for failed and empty navigation results."),
        new("Improve workspace load progress", "Show the current loading stage and allow safe cancellation.",
            "Users need feedback while large repositories are being opened.",
            "Report discovery and project loading stages through the existing progress contract.",
            "The caller observes discovery and project-loading progress in order.", "Integration test recording progress events.",
            "Cancellation leaves the previously selected workspace usable.", "Cancel a staged load and verify the active workspace.",
            "Keep the previous workspace active until the replacement load completes.",
            "Progress events and cancellation handling with an integration test covering staged workspace loading."),
        new("Validate assembly export metadata", "Preserve required metadata when exporting a sample assembly.",
            "An export can succeed while omitting information required by the downstream consumer.",
            "Validate metadata mapping and the existing export result contract.",
            "The exported assembly contains all required metadata fields.", "Compare exported fixture metadata to expected values.",
            "Missing optional metadata is handled according to the contract.", "Regression fixture with omitted optional fields.",
            "Maintain the downstream metadata schema and optional field compatibility.",
            "Export metadata mapping and fixture comparison evidence for required and optional fields."),
    ];
}