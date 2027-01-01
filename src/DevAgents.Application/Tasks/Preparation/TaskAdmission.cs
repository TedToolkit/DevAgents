// -----------------------------------------------------------------------
// <copyright file="TaskAdmission.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

internal sealed class TaskAdmission
{
    private readonly Dictionary<TaskIssueSelection, ObservedIssue> _sources;

    private readonly Dictionary<(TaskIssueSelection Source, string Key), SourceRequirement> _requirements = [];

    private readonly HashSet<(TaskIssueSelection Source, string RequirementId)> _covered;

    private readonly List<RequirementInventory> _inventories;

    private readonly List<PreparedTask> _tasks;

    private readonly Dictionary<string, (int Id, string Branch)> _proposed = new(StringComparer.Ordinal);

    private readonly HashSet<(TaskIssueSelection Source, string Key)> _unresolved = [];

    private readonly List<PreparationQuestion> _withheldReuse = [];

    private readonly TaskPreparation _preparation;

    private readonly IReadOnlyDictionary<string, string> _targets;

    private readonly Dictionary<TaskIssueSelection, IssueDefinitionReference> _definitions;

    private TaskAdmission(TaskProjectData data, TaskPreparation preparation, IReadOnlyDictionary<string, string> targets,
        IReadOnlyList<IssueDefinition>? definitions)
    {
        _sources = data.IssueSnapshots.Where(source => preparation.Sources.Contains(source.Reference))
            .ToDictionary(source => source.Reference);
        _covered = TaskProjectData.Allocations(data.Tasks.Where(task => task.RetainsIssueCoverage).Select(task => task.Current));
        _inventories = [.. data.Inventories,];
        _tasks = [.. data.Tasks,];
        _preparation = preparation;
        _targets = targets;
        _definitions = definitions?.ToDictionary(item => item.Source, IssueDefinitionPlanning.Reference) ?? [];
        if (definitions is null)
        {
            return;
        }

        if (!_definitions.Keys.ToHashSet().SetEquals(_sources.Keys))
        {
            throw new InvalidDataException("Task planning requires the validated definitions of the selected Issues.");
        }

        foreach (var definition in definitions)
        {
            var existing = _inventories.FirstOrDefault(item => item.Source == definition.Source);
            if (existing is null)
            {
                TaskProjectData.ValidateRequirements(definition.Requirements);
                _inventories.Add(definition.Inventory);
            }
            else if (!IssueDefinitionPlanning.SameRequirements(existing, definition))
            {
                throw new InvalidDataException("The current Issue Definition requires reconciliation with existing coverage.");
            }
        }
    }

    public static TaskProjectData Apply(TaskProjectData data, TaskPreparation preparation, PlannerProposal proposal,
        IReadOnlyDictionary<string, string> targets, IReadOnlyList<IssueDefinition>? definitions = null)
    {
        var admission = new TaskAdmission(data, preparation, targets, definitions);
        return admission.Build(data, proposal);
    }

    private TaskProjectData Build(TaskProjectData data, PlannerProposal proposal)
    {
        RequireText(proposal.Rationale);
        ArgumentNullException.ThrowIfNull(proposal.Inventories);
        ArgumentNullException.ThrowIfNull(proposal.Tasks);
        ArgumentNullException.ThrowIfNull(proposal.ReuseTasks);
        ArgumentNullException.ThrowIfNull(proposal.UnresolvedRequirements);
        if (proposal.Inventories.Any(item => item is null) || proposal.Tasks.Any(item => item is null)
            || proposal.ReuseTasks.Any(item => item is null) || proposal.UnresolvedRequirements.Any(item => item is null))
        {
            throw new InvalidDataException("The Planner returned a null proposal record.");
        }

        var nextTaskId = data.TaskHighWater;
        ReadInventories(proposal.Inventories);
        foreach (var unresolved in proposal.UnresolvedRequirements)
        {
            if (!_unresolved.Add((new(unresolved.IssueId, unresolved.Revision), unresolved.RequirementKey)))
            {
                throw new InvalidDataException("The proposal repeats an unresolved requirement.");
            }
        }

        foreach (var delivery in proposal.Tasks)
        {
            RequireText(delivery.Key);
            if (!_proposed.TryAdd(delivery.Key, (checked(++nextTaskId), delivery.TargetBranch)))
            {
                throw new InvalidDataException("The proposal repeats a Task key.");
            }
        }

        foreach (var delivery in proposal.Tasks)
        {
            AddDelivery(delivery);
        }

        var reused = new HashSet<int>();
        foreach (var reuse in proposal.ReuseTasks)
        {
            if (!reused.Add(reuse.TaskId))
            {
                throw new InvalidDataException("The proposal repeats an existing Task.");
            }

            ReuseDelivery(reuse);
        }

        var questions = ResolveQuestions(proposal.UnresolvedRequirements);
        questions.AddRange(_withheldReuse);
        ValidateGraph(_tasks);
        RemoveUnresolvedDeliveries(proposal.Tasks, questions);
        var admitted = data with
        {
            Tasks = _tasks.ToArray(),
            Inventories = _inventories.ToArray(),
            TaskHighWater = Math.Max(data.TaskHighWater, _tasks.Select(task => task.Id).DefaultIfEmpty().Max()),
        };
        return CompleteSelection(admitted, _preparation with { Questions = questions, Rationale = proposal.Rationale, }, _targets);
    }

    internal static TaskProjectData CompleteSelection(TaskProjectData data, TaskPreparation preparation,
        IReadOnlyDictionary<string, string> targets)
    {
        var tasks = data.Tasks.ToList();
        if (preparation.Queue)
        {
            QueueCompleteSelection(tasks, preparation.Sources, targets);
        }

        var questions = preparation.Questions.Concat(PlanningContextQuestions(tasks, preparation.Sources, targets)).ToArray();
        return (data with { Tasks = tasks.ToArray(), }).WithPreparation(preparation with
        {
            Status = questions.Length == 0 ? PreparationStatus.Prepared : PreparationStatus.NeedsInput,
            TaskIds = LinkedTasks(tasks, preparation.Sources),
            Questions = questions,
            Diagnostic = null,
        });
    }

    public static int[] LinkedTasks(IEnumerable<PreparedTask> tasks, IReadOnlyList<TaskIssueSelection> sources)
    {
        var selected = sources.ToHashSet();
        return tasks.Where(task => task.RetainsIssueCoverage && task.Current.Sources.Any(source =>
                selected.Contains(source.Source)))
            .Select(task => task.Id).ToArray();
    }

    private static void QueueCompleteSelection(List<PreparedTask> tasks, IReadOnlyList<TaskIssueSelection> sources,
        IReadOnlyDictionary<string, string> targets)
    {
        var selected = sources.ToHashSet();
        var order = tasks.Select(task => task.QueueOrder).DefaultIfEmpty().Max() ?? 0;
        for (var index = 0; index < tasks.Count; index++)
        {
            var task = tasks[index];
            if (task.QueueOrder is null && task.LastControlAction != TaskControlAction.Cancel
                && task.Current.ConfirmationItems is not { Count: > 0, }
                && TaskProjectData.MatchesTarget(task.Current, targets)
                && task.Current.Sources.Count > 0 && task.Current.Sources.All(source => selected.Contains(source.Source)))
            {
                tasks[index] = task with { QueueOrder = ++order, };
            }
        }
    }

    private static PreparationQuestion[] PlanningContextQuestions(IReadOnlyList<PreparedTask> tasks,
        IReadOnlyList<TaskIssueSelection> sources, IReadOnlyDictionary<string, string> targets)
    {
        var selected = sources.ToHashSet();
        return tasks.Where(task => task.RetainsIssueCoverage && !TaskProjectData.MatchesTarget(task.Current, targets))
            .SelectMany(task => task.Current.Sources.Where(source =>
                    selected.Contains(source.Source))
                .Select(source => new PreparationQuestion(source.Source.IssueId, "",
                    $"Task {task.Reference}'s target planning revision changed. Reconcile its definition."))).ToArray();
    }

    private void ReadInventories(IReadOnlyList<PlannerProposal.Inventory> inventories)
    {
        var seen = new HashSet<TaskIssueSelection>();
        foreach (var inventory in inventories)
        {
            var key = new TaskIssueSelection(inventory.IssueId, inventory.Revision);
            if (!_sources.TryGetValue(key, out var source) || !seen.Add(key) || inventory.Requirements is not { Count: > 0, }
                || inventory.Requirements.Any(item => item is null))
            {
                throw new InvalidDataException("Every selected Issue revision requires one nonempty requirement inventory.");
            }

            ReadInventory(source, inventory.Requirements);
        }

        if (seen.Count == _sources.Count)
        {
            return;
        }

        throw new InvalidDataException("The proposal omits a selected Issue.");
    }

    private void ReadInventory(ObservedIssue source, IReadOnlyList<SourceRequirement> proposed)
    {
        var existing = _inventories.FirstOrDefault(item => item.Source == source.Reference);
        if (existing is not null && (existing.Requirements.Count != proposed.Count
                || !existing.Requirements.All(item => proposed.Contains(item))))
        {
            throw new InvalidDataException("The proposal changed a frozen source requirement inventory.");
        }

        var items = new List<SourceRequirement>();
        foreach (var item in proposed)
        {
            RequireText(item.Id);
            var requirement = existing is null
                ? new SourceRequirement(Guid.NewGuid().ToString("N"), item.Text, item.TargetBranch ?? _preparation.EffectiveTarget,
                    item.Kind)
                : item;
            if (!_requirements.TryAdd((source.Reference, item.Id), requirement))
            {
                throw new InvalidDataException("The proposal repeats a source requirement.");
            }

            items.Add(requirement);
        }

        TaskProjectData.ValidateRequirements(items);
        if (existing is not null)
        {
            return;
        }

        _inventories.Add(new(source.Reference, items.ToArray()));
    }

    private void AddDelivery(PlannerProposal.Delivery delivery)
    {
        if (!_targets.TryGetValue(delivery.TargetBranch, out var revision) || string.IsNullOrWhiteSpace(revision))
        {
            throw new InvalidDataException("The Task target has no verified planning revision.");
        }

        var criteria = CreateCriteria(delivery.AcceptanceCriteria);
        var sources = Allocate(delivery.Coverage, criteria, delivery.TargetBranch);
        if (criteria.Values.Any(criterion => !sources.SelectMany(source => source.Coverage)
                .Any(coverage => coverage.CriterionIds.Contains(criterion.Id))))
        {
            throw new InvalidDataException("Each new acceptance criterion must trace to a source requirement.");
        }

        var prerequisites = ReadPrerequisites(delivery.Prerequisites, sources);
        var confirmationItems = delivery.ConfirmationItems
            ?.Where(item => item is not null && !string.IsNullOrWhiteSpace(item.Question))
            .ToArray();
        var definition = new TaskDefinition(1, delivery.Kind, delivery.Title, delivery.Objective, delivery.Context,
            delivery.Scope, delivery.Constraints, criteria.Values.ToArray(), delivery.TargetBranch, revision, sources,
            prerequisites, delivery.Deliverable,
            ConfirmationItems: confirmationItems is { Length: > 0, } ? confirmationItems : null);
        TaskProjectData.ValidateDefinition(definition);
        var intent = Intent(definition);
        if (_tasks.Any(task => task.RetainsIssueCoverage && Intent(task.Current) == intent && !RevisitsIssue(task.Current, definition)))
        {
            throw new InvalidDataException("A matching Task already exists. Reuse its acceptance criteria.");
        }

        _tasks.Add(new(_proposed[delivery.Key].Id, [definition,], null));
    }

    private static Dictionary<string, TaskCriterion> CreateCriteria(IReadOnlyList<PlannerProposal.Criterion> proposed)
    {
        if (proposed is not { Count: > 0, } || proposed.Any(item => item is null))
        {
            throw new InvalidDataException("A Task requires verifiable acceptance criteria.");
        }

        var criteria = new Dictionary<string, TaskCriterion>(StringComparer.Ordinal);
        foreach (var criterion in proposed)
        {
            RequireText(criterion.Key);
            if (!criteria.TryAdd(criterion.Key, new(Guid.NewGuid().ToString("N"), criterion.Outcome, criterion.Proof, criterion.Kind)))
            {
                throw new InvalidDataException("The Task repeats an acceptance criterion.");
            }
        }

        return criteria;
    }

    private TaskSource[] Allocate(IReadOnlyList<PlannerProposal.Allocation> allocations,
        Dictionary<string, TaskCriterion> criteria, string targetBranch)
    {
        if (allocations is not { Count: > 0, } || allocations.Any(item => item is null))
        {
            throw new InvalidDataException("A Task requires at least one source requirement.");
        }

        var sources = new Dictionary<TaskIssueSelection, List<TaskCoverage>>();
        foreach (var allocation in allocations)
        {
            var sourceKey = new TaskIssueSelection(allocation.IssueId, allocation.Revision);
            var requirement = ClaimRequirement(sourceKey, allocation.RequirementKey);
            var mapped = TaskProjectData.ResolveCoverage(requirement, targetBranch, allocation.CriterionKeys, criteria);

            if (!sources.TryGetValue(sourceKey, out var coverage))
            {
                coverage = [];
                sources.Add(sourceKey, coverage);
            }

            coverage.Add(new(requirement.Id, mapped));
        }

        return sources.Select(pair => new TaskSource(pair.Key, pair.Value.ToArray(), _definitions.GetValueOrDefault(pair.Key)))
            .ToArray();
    }

    private SourceRequirement ClaimRequirement(TaskIssueSelection source, string key)
    {
        if (!_requirements.TryGetValue((source, key), out var requirement)
            || !_covered.Add((source, requirement.Id)))
        {
            throw new InvalidDataException("A source requirement is unknown or already assigned.");
        }

        return requirement;
    }

    private TaskPrerequisite[] ReadPrerequisites(IReadOnlyList<PlannerProposal.Dependency> dependencies, IReadOnlyList<TaskSource> sources)
    {
        if (dependencies?.Any(item => item is null) != false)
        {
            throw new InvalidDataException("The proposal has malformed prerequisites.");
        }

        var result = new List<TaskPrerequisite>();
        var unresolved = new HashSet<(TaskIssueSelection Source, string Key)>();
        foreach (var dependency in dependencies)
        {
            RequireText(dependency.RequiredOutcome);
            var references = (dependency.ProposedTaskKey is null ? 0 : 1) + (dependency.ExistingTaskId is null ? 0 : 1)
                + (dependency.ExternalIssue is null ? 0 : 1) + (dependency.UnresolvedIssueId is null ? 0 : 1);
            if (references != 1)
            {
                throw new InvalidDataException("A prerequisite requires one explicit reference.");
            }

            if (dependency.UnresolvedIssueId is { } issueId)
            {
                if (dependency.UnresolvedRevision is null || dependency.UnresolvedRequirementKey is null
                    || !_unresolved.Contains((new(issueId, dependency.UnresolvedRevision), dependency.UnresolvedRequirementKey))
                    || !unresolved.Add((new(issueId, dependency.UnresolvedRevision), dependency.UnresolvedRequirementKey)))
                {
                    throw new InvalidDataException("The prerequisite refers to an unknown or repeated unresolved requirement.");
                }

                continue;
            }

            if (dependency.UnresolvedRevision is not null || dependency.UnresolvedRequirementKey is not null)
            {
                throw new InvalidDataException("An unresolved prerequisite reference is incomplete.");
            }

            var prerequisite = ResolvePrerequisite(dependency, sources);
            if (result.Any(item => item.TaskId == prerequisite.TaskId && item.ExternalIssue == prerequisite.ExternalIssue))
            {
                throw new InvalidDataException("The Task repeats a prerequisite.");
            }

            result.Add(prerequisite);
        }

        return result.ToArray();
    }

    private TaskPrerequisite ResolvePrerequisite(PlannerProposal.Dependency dependency, IReadOnlyList<TaskSource> sources)
    {
        int? taskId = dependency.ExistingTaskId;
        string? target = dependency.TargetBranch;
        if (dependency.ProposedTaskKey is { } key)
        {
            if (!_proposed.TryGetValue(key, out var proposed))
            {
                throw new InvalidDataException("The prerequisite refers to an unknown proposal.");
            }

            taskId = proposed.Id;
            target = RequireCompatibleTarget(target, proposed.Branch);
        }
        else if (taskId is { } existingId)
        {
            var task = _tasks.FirstOrDefault(item => item.Id == existingId && item.RetainsIssueCoverage)
                ?? throw new InvalidDataException("The prerequisite refers to an unknown Task.");
            target = RequireCompatibleTarget(target, task.Current.TargetBranch);
        }

        if (dependency.ExternalIssue is { } external && !ValidExternalIssue(external, sources))
        {
            throw new InvalidDataException("An external prerequisite must refer to a supported native Issue named in the source.");
        }

        return new(taskId, dependency.ExternalIssue, dependency.RequiredOutcome, target);
    }

    private static string RequireCompatibleTarget(string? stated, string actual)
    {
        if (stated is null || stated == actual)
        {
            return actual;
        }

        throw new InvalidDataException("A local prerequisite specifies an incompatible target.");
    }

    internal static bool IsNativeIssueUrl(string external)
    {
        if (!Uri.TryCreate(external, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
        {
            return false;
        }

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 4 || segments[^2] != "issues" || !long.TryParse(segments[^1], NumberStyles.None,
                CultureInfo.InvariantCulture, out var number) || number <= 0)
        {
            return false;
        }

        return uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ? segments.Length == 4 : segments[^3] == "-";
    }

    private bool ValidExternalIssue(string external, IReadOnlyList<TaskSource> sources)
    {
        return IsNativeIssueUrl(external) && sources.Any(source =>
            _sources[source.Source].Issue.Body?.Contains(external, StringComparison.Ordinal) is true);
    }

    private void RemoveUnresolvedDeliveries(IReadOnlyList<PlannerProposal.Delivery> proposals, List<PreparationQuestion> questions)
    {
        var blocked = proposals.Where(item => item.Prerequisites.Any(dependency => dependency.UnresolvedIssueId.HasValue))
            .Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
        var previousCount = -1;
        while (previousCount != blocked.Count)
        {
            previousCount = blocked.Count;
            foreach (var delivery in proposals.Where(item => item.Prerequisites.Any(dependency =>
                         dependency.ProposedTaskKey is { } key && blocked.Contains(key))))
            {
                blocked.Add(delivery.Key);
            }
        }

        foreach (var key in blocked)
        {
            var taskId = _proposed[key].Id;
            var task = _tasks.Single(item => item.Id == taskId);
            foreach (var source in task.Current.Sources)
            {
                questions.AddRange(source.Coverage.Select(coverage => new PreparationQuestion(source.Source.IssueId,
                    coverage.RequirementId, "A required prerequisite has unresolved preparation input.")));
            }

            _tasks.Remove(task);
        }
    }

    private void ReuseDelivery(PlannerProposal.Reuse reuse)
    {
        var index = _tasks.FindIndex(item => item.Id == reuse.TaskId && item.RetainsIssueCoverage);
        if (index < 0)
        {
            throw new InvalidDataException("The proposal refers to an unknown existing Task.");
        }

        var task = _tasks[index];
        var current = task.Current;
        if (current.Revision != reuse.DefinitionRevision || !_targets.TryGetValue(current.TargetBranch, out var targetRevision))
        {
            throw new InvalidDataException("The proposed existing Task revision or target is obsolete.");
        }

        var additions = Allocate(reuse.Coverage, current.AcceptanceCriteria.ToDictionary(item => item.Id), current.TargetBranch);
        if (targetRevision != current.PlanningRevision)
        {
            _withheldReuse.AddRange(additions.SelectMany(source => source.Coverage.Select(coverage => new PreparationQuestion(
                source.Source.IssueId, coverage.RequirementId,
                $"Task {task.Reference} needs target reconciliation before new coverage."))));
            return;
        }

        var sources = current.Sources.ToList();
        foreach (var addition in additions)
        {
            var previous = sources.FindIndex(source => source.Source.IssueId == addition.Source.IssueId);
            if (previous < 0)
            {
                sources.Add(addition);
                continue;
            }

            var existing = sources[previous];
            if (existing.Source.Revision != addition.Source.Revision)
            {
                throw new InvalidDataException("The existing Task has a different source revision.");
            }

            if (existing.Definition is not null && addition.Definition is not null && existing.Definition != addition.Definition)
            {
                throw new InvalidDataException("The existing Task refers to a different Issue Definition revision.");
            }

            sources[previous] = existing with
            {
                Coverage = [.. existing.Coverage, .. addition.Coverage,],
                Definition = existing.Definition ?? addition.Definition,
            };
        }

        var revision = current with { Revision = current.Revision + 1, Sources = sources.ToArray(), };
        _tasks[index] = task with { Revisions = [.. task.Revisions, revision,], };
    }

    private List<PreparationQuestion> ResolveQuestions(IReadOnlyList<PlannerProposal.Unresolved> unresolved)
    {
        var questions = new List<PreparationQuestion>();
        foreach (var item in unresolved)
        {
            RequireText(item.Question);
            var requirement = ClaimRequirement(new(item.IssueId, item.Revision), item.RequirementKey);
            questions.Add(new(item.IssueId, requirement.Id, item.Question));
        }

        if (_requirements.Any(pair => !_covered.Contains((pair.Key.Source, pair.Value.Id))))
        {
            throw new InvalidDataException("The proposal omits an unresolved or uncovered source requirement.");
        }

        return questions;
    }

    internal static void ValidateGraph(IReadOnlyList<PreparedTask> tasks)
    {
        var remaining = tasks.ToDictionary(task => task.Id,
            task => task.Current.Prerequisites.Where(item => item.TaskId.HasValue).Select(item => item.TaskId!.Value).ToHashSet());
        while (remaining.Count > 0)
        {
            var ready = remaining.Where(pair => pair.Value.Count == 0).Select(pair => pair.Key).ToArray();
            if (ready.Length == 0)
            {
                throw new InvalidDataException("The Task graph has a missing or cyclic prerequisite.");
            }

            foreach (var id in ready)
            {
                remaining.Remove(id);
            }

            foreach (var dependencies in remaining.Values)
            {
                dependencies.ExceptWith(ready);
            }
        }
    }

    /// <summary>A later source revision can describe the same outcome while retaining the old evidence.</summary>
    internal static bool RevisitsIssue(TaskDefinition prior, TaskDefinition next)
    {
        return prior.Sources.Any(old => next.Sources.Any(item => old.Source.IssueId == item.Source.IssueId
            && old.Source.Revision != item.Source.Revision))
            && !prior.Sources.Any(old => next.Sources.Any(item => old.Source == item.Source));
    }

    internal static (string Target, string Change) Intent(TaskDefinition definition)
    {
        var builder = new StringBuilder();
        Append(builder, [definition.Objective,]);
        Append(builder, definition.Scope);
        var outcomes = definition.AcceptanceCriteria.Where(criterion => criterion.Kind == TaskCriterionKind.Outcome).ToArray();
        Append(builder, (outcomes.Length == 0 ? definition.AcceptanceCriteria : outcomes).Select(criterion => criterion.Outcome));
        return (definition.TargetBranch, builder.ToString());
    }

    private static void Append(StringBuilder builder, IEnumerable<string> values)
    {
        foreach (var value in values.Select(Normalize).Order(StringComparer.Ordinal))
        {
            builder.Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value);
        }

        builder.Append(';');
    }

    internal static string Normalize(string text)
    {
        return string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
    }

    internal static bool HasUniqueText(IReadOnlyList<string>? values)
    {
        return values is { Count: > 0, } && !values.Any(string.IsNullOrWhiteSpace)
            && values.Select(Normalize).Distinct(StringComparer.Ordinal).Count() == values.Count;
    }

    private static void RequireText(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        throw new InvalidDataException("The Planner omitted mandatory text.");
    }
}