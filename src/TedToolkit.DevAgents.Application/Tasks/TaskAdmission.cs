using System.Globalization;
using System.Text;

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Tasks;

internal sealed class TaskAdmission
{
    private readonly Dictionary<(long IssueId, string Revision), ObservedIssue> _sources;

    private readonly Dictionary<(long IssueId, string Revision, string Key), SourceRequirement> _requirements = [];

    private readonly HashSet<(long IssueId, string Revision, string Id)> _covered;

    private readonly List<RequirementInventory> _inventories;

    private readonly List<PreparedTask> _tasks;

    private readonly Dictionary<string, string> _proposedBranches = new(StringComparer.Ordinal);

    private readonly HashSet<(long IssueId, string Revision, string Key)> _unresolved = [];

    private readonly List<PreparationQuestion> _withheldReuse = [];

    private readonly TaskPreparation _preparation;

    private readonly IReadOnlyDictionary<string, string> _targets;

    private TaskAdmission(TaskProjectData data, TaskPreparation preparation, IReadOnlyDictionary<string, string> targets)
    {
        _sources = preparation.Sources.ToDictionary(source => (source.Issue.Id, source.Revision));
        _covered = data.Tasks.SelectMany(task => task.Current.Sources)
            .SelectMany(source => source.Coverage.Select(item => (source.Snapshot.Issue.Id, source.Snapshot.Revision, item.RequirementId)))
            .ToHashSet();
        _inventories = [.. data.Inventories,];
        _tasks = [.. data.Tasks,];
        _preparation = preparation;
        _targets = targets;
    }

    public static TaskProjectData Apply(TaskProjectData data, TaskPreparation preparation, PlannerProposal proposal,
        IReadOnlyDictionary<string, string> targets)
    {
        var admission = new TaskAdmission(data, preparation, targets);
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

        ReadInventories(proposal.Inventories);
        foreach (var unresolved in proposal.UnresolvedRequirements)
        {
            if (!_unresolved.Add((unresolved.IssueId, unresolved.Revision, unresolved.RequirementKey)))
            {
                throw new InvalidDataException("The proposal repeats an unresolved requirement.");
            }
        }

        var newIds = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var delivery in proposal.Tasks)
        {
            RequireText(delivery.Key);
            if (!newIds.TryAdd(delivery.Key, Guid.NewGuid()) || !_proposedBranches.TryAdd(delivery.Key, delivery.TargetBranch))
            {
                throw new InvalidDataException("The proposal repeats a Task key.");
            }
        }

        foreach (var delivery in proposal.Tasks)
        {
            AddDelivery(delivery, newIds);
        }

        var reused = new HashSet<Guid>();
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
        RemoveUnresolvedDeliveries(proposal.Tasks, newIds, questions);
        var linked = LinkedTasks(_tasks, _preparation.Sources);
        if (_preparation.Queue)
        {
            QueueCompleteSelection(_tasks, _preparation.Sources, _targets);
            questions.AddRange(QueueContextQuestions(_tasks, _preparation.Sources, _targets));
        }

        var result = _preparation with
        {
            Status = questions.Count == 0 ? PreparationStatus.Prepared : PreparationStatus.NeedsInput,
            TaskIds = linked,
            Questions = questions,
            Rationale = proposal.Rationale,
            Diagnostic = null,
        };
        return data with
        {
            Tasks = _tasks.ToArray(),
            Inventories = _inventories.ToArray(),
            Preparations = [.. data.Preparations.Where(item => item.Id != result.Id), result,],
        };
    }

    public static Guid[] LinkedTasks(IEnumerable<PreparedTask> tasks, IReadOnlyList<ObservedIssue> sources)
    {
        var selected = sources.Select(source => (source.Issue.Id, source.Revision)).ToHashSet();
        return tasks.Where(task => task.Current.Sources.Any(source =>
                selected.Contains((source.Snapshot.Issue.Id, source.Snapshot.Revision))))
            .Select(task => task.Id).ToArray();
    }

    public static void QueueCompleteSelection(List<PreparedTask> tasks, IReadOnlyList<ObservedIssue> sources,
        IReadOnlyDictionary<string, string> targets)
    {
        var selected = sources.Select(source => (source.Issue.Id, source.Revision)).ToHashSet();
        var order = tasks.Select(task => task.QueueOrder).DefaultIfEmpty().Max() ?? 0;
        for (var index = 0; index < tasks.Count; index++)
        {
            var task = tasks[index];
            if (task.QueueOrder is null && targets.TryGetValue(task.Current.TargetBranch, out var revision)
                && revision == task.Current.PlanningRevision && task.Current.Sources.All(source =>
                    selected.Contains((source.Snapshot.Issue.Id, source.Snapshot.Revision))))
            {
                tasks[index] = task with { QueueOrder = ++order, };
            }
        }
    }

    internal static PreparationQuestion[] QueueContextQuestions(IReadOnlyList<PreparedTask> tasks, IReadOnlyList<ObservedIssue> sources,
        IReadOnlyDictionary<string, string> targets)
    {
        var selected = sources.Select(source => (source.Issue.Id, source.Revision)).ToHashSet();
        return tasks.Where(task => task.QueueOrder is null
                && task.Current.Sources.All(source => selected.Contains((source.Snapshot.Issue.Id, source.Snapshot.Revision)))
                && (!targets.TryGetValue(task.Current.TargetBranch, out var revision) || revision != task.Current.PlanningRevision))
            .SelectMany(task => task.Current.Sources.Select(source => new PreparationQuestion(source.Snapshot.Issue.Id, "",
                $"Task {task.Reference}'s target planning revision changed. Reconcile its definition before queueing."))).ToArray();
    }

    private void ReadInventories(IReadOnlyList<PlannerProposal.Inventory> inventories)
    {
        var seen = new HashSet<(long, string)>();
        foreach (var inventory in inventories)
        {
            var key = (inventory.IssueId, inventory.Revision);
            if (!_sources.TryGetValue(key, out var source) || !seen.Add(key) || inventory.Requirements is not { Count: > 0, }
                || inventory.Requirements.Any(item => item is null))
            {
                throw new InvalidDataException("Every selected Issue revision requires one nonempty requirement inventory.");
            }

            if (_covered.Any(item => item.IssueId == key.IssueId && item.Revision != key.Revision))
            {
                throw new InvalidDataException("An admitted Issue revision changed. Reconcile its existing Tasks before preparing it.");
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
        var existing = _inventories.FirstOrDefault(item => item.Source.Issue.Id == source.Issue.Id
            && item.Source.Revision == source.Revision);
        if (existing is not null && (existing.Requirements.Count != proposed.Count
                || !existing.Requirements.All(item => proposed.Contains(item))))
        {
            throw new InvalidDataException("The proposal changed a frozen source requirement inventory.");
        }

        var items = new List<SourceRequirement>();
        var uniqueText = new HashSet<(string Text, string Target)>();
        foreach (var item in proposed)
        {
            RequireText(item.Id);
            RequireText(item.Text);
            if (!Enum.IsDefined(item.Kind))
            {
                throw new InvalidDataException("A source requirement has an invalid Outcome/Frame classification.");
            }

            var requirement = existing is null
                ? new SourceRequirement(Guid.NewGuid().ToString("N"), item.Text, item.TargetBranch ?? _preparation.EffectiveTarget,
                    item.Kind)
                : item;
            if (!_requirements.TryAdd((source.Issue.Id, source.Revision, item.Id), requirement)
                || !uniqueText.Add((Normalize(item.Text), requirement.TargetBranch ?? _preparation.EffectiveTarget)))
            {
                throw new InvalidDataException("The proposal repeats a source requirement.");
            }

            items.Add(requirement);
        }

        if (existing is not null)
        {
            return;
        }

        _inventories.Add(new(source, items.ToArray()));
    }

    private void AddDelivery(PlannerProposal.Delivery delivery, Dictionary<string, Guid> newIds)
    {
        RequireText(delivery.Kind);
        RequireText(delivery.Title);
        RequireText(delivery.Objective);
        RequireText(delivery.Context);
        RequireText(delivery.Deliverable);
        ValidateTextList(delivery.Scope);
        ValidateTextList(delivery.Constraints);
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

        var prerequisites = ReadPrerequisites(delivery.Prerequisites, newIds, sources);
        var definition = new TaskDefinition(1, delivery.Kind, delivery.Title, delivery.Objective, delivery.Context,
            delivery.Scope, delivery.Constraints, criteria.Values.ToArray(), delivery.TargetBranch, revision, sources,
            prerequisites, delivery.Deliverable);
        if (_tasks.Any(task => SameIntent(task.Current, definition)))
        {
            throw new InvalidDataException("A matching Task already exists. Reuse its acceptance criteria.");
        }

        var number = _tasks.Select(task => task.Number).DefaultIfEmpty().Max() + 1;
        _tasks.Add(new(newIds[delivery.Key], number, [definition,], null));
    }

    private static Dictionary<string, TaskCriterion> CreateCriteria(IReadOnlyList<PlannerProposal.Criterion> proposed)
    {
        if (proposed is not { Count: > 0, } || proposed.Any(item => item is null))
        {
            throw new InvalidDataException("A Task requires verifiable acceptance criteria.");
        }

        var criteria = new Dictionary<string, TaskCriterion>(StringComparer.Ordinal);
        var outcomes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var criterion in proposed)
        {
            RequireText(criterion.Key);
            RequireText(criterion.Outcome);
            RequireText(criterion.Proof);
            if (!Enum.IsDefined(criterion.Kind)
                || !criteria.TryAdd(criterion.Key, new(Guid.NewGuid().ToString("N"), criterion.Outcome, criterion.Proof, criterion.Kind))
                || !outcomes.Add(Normalize(criterion.Outcome)))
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

        var sources = new Dictionary<(long, string), List<TaskCoverage>>();
        foreach (var allocation in allocations)
        {
            var requirement = ClaimRequirement(allocation.IssueId, allocation.Revision, allocation.RequirementKey);
            if ((requirement.TargetBranch ?? _preparation.EffectiveTarget) != targetBranch)
            {
                throw new InvalidDataException("Source requirements with incompatible targets cannot share a Task.");
            }

            if (allocation.CriterionKeys is not { Count: > 0, }
                || allocation.CriterionKeys.Distinct(StringComparer.Ordinal).Count() != allocation.CriterionKeys.Count
                || allocation.CriterionKeys.Any(key => !criteria.ContainsKey(key)))
            {
                throw new InvalidDataException("A source requirement references invalid acceptance criteria.");
            }

            var mapped = allocation.CriterionKeys.Select(key => criteria[key]).ToArray();
            if (!ValidCriterionKinds(requirement.Kind, mapped))
            {
                throw new InvalidDataException("An Outcome or Frame requirement has incompatible acceptance coverage.");
            }

            var sourceKey = (allocation.IssueId, allocation.Revision);
            if (!sources.TryGetValue(sourceKey, out var coverage))
            {
                coverage = [];
                sources.Add(sourceKey, coverage);
            }

            coverage.Add(new(requirement.Id, requirement.Text,
                mapped.Select(criterion => criterion.Id).ToArray()));
        }

        return sources.Select(pair => new TaskSource(_sources[pair.Key], pair.Value.ToArray())).ToArray();
    }

    internal static bool ValidCriterionKinds(TaskCriterionKind kind, IReadOnlyList<TaskCriterion> criteria)
    {
        return kind == TaskCriterionKind.Frame ? criteria.All(item => item.Kind == TaskCriterionKind.Frame)
            : criteria.Any(item => item.Kind == TaskCriterionKind.Outcome);
    }

    private SourceRequirement ClaimRequirement(long issueId, string revision, string key)
    {
        if (!_requirements.TryGetValue((issueId, revision, key), out var requirement)
            || !_covered.Add((issueId, revision, requirement.Id)))
        {
            throw new InvalidDataException("A source requirement is unknown or already assigned.");
        }

        return requirement;
    }

    private TaskPrerequisite[] ReadPrerequisites(IReadOnlyList<PlannerProposal.Dependency> dependencies,
        Dictionary<string, Guid> newIds, IReadOnlyList<TaskSource> sources)
    {
        if (dependencies?.Any(item => item is null) != false)
        {
            throw new InvalidDataException("The proposal has malformed prerequisites.");
        }

        var result = new List<TaskPrerequisite>();
        var unresolved = new HashSet<(long, string, string)>();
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
                    || !_unresolved.Contains((issueId, dependency.UnresolvedRevision, dependency.UnresolvedRequirementKey))
                    || !unresolved.Add((issueId, dependency.UnresolvedRevision, dependency.UnresolvedRequirementKey)))
                {
                    throw new InvalidDataException("The prerequisite refers to an unknown or repeated unresolved requirement.");
                }

                continue;
            }

            if (dependency.UnresolvedRevision is not null || dependency.UnresolvedRequirementKey is not null)
            {
                throw new InvalidDataException("An unresolved prerequisite reference is incomplete.");
            }

            var prerequisite = ResolvePrerequisite(dependency, newIds, sources);
            if (result.Any(item => item.TaskId == prerequisite.TaskId && item.ExternalIssue == prerequisite.ExternalIssue))
            {
                throw new InvalidDataException("The Task repeats a prerequisite.");
            }

            result.Add(prerequisite);
        }

        return result.ToArray();
    }

    private TaskPrerequisite ResolvePrerequisite(PlannerProposal.Dependency dependency, Dictionary<string, Guid> newIds,
        IReadOnlyList<TaskSource> sources)
    {
        Guid? taskId = dependency.ExistingTaskId;
        string? target = dependency.TargetBranch;
        if (dependency.ProposedTaskKey is { } key)
        {
            if (!newIds.TryGetValue(key, out var id))
            {
                throw new InvalidDataException("The prerequisite refers to an unknown proposal.");
            }

            taskId = id;
            target = RequireCompatibleTarget(target, _proposedBranches[key]);
        }
        else if (taskId is { } existingId)
        {
            var task = _tasks.FirstOrDefault(item => item.Id == existingId)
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

    private static bool ValidExternalIssue(string external, IReadOnlyList<TaskSource> sources)
    {
        return IsNativeIssueUrl(external) && sources.Any(source =>
            source.Snapshot.Issue.Body?.Contains(external, StringComparison.Ordinal) is true);
    }

    private void RemoveUnresolvedDeliveries(IReadOnlyList<PlannerProposal.Delivery> proposals, Dictionary<string, Guid> newIds,
        List<PreparationQuestion> questions)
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
            var taskId = newIds[key];
            var task = _tasks.Single(item => item.Id == taskId);
            foreach (var source in task.Current.Sources)
            {
                questions.AddRange(source.Coverage.Select(coverage => new PreparationQuestion(source.Snapshot.Issue.Id,
                    coverage.RequirementId, "A required prerequisite has unresolved preparation input.")));
            }

            _tasks.Remove(task);
        }
    }

    private void ReuseDelivery(PlannerProposal.Reuse reuse)
    {
        var index = _tasks.FindIndex(item => item.Id == reuse.TaskId);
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
                source.Snapshot.Issue.Id, coverage.RequirementId,
                $"Task {task.Reference} needs target reconciliation before new coverage."))));
            return;
        }

        var sources = current.Sources.ToList();
        foreach (var addition in additions)
        {
            var previous = sources.FindIndex(source => source.Snapshot.Issue.Id == addition.Snapshot.Issue.Id);
            if (previous < 0)
            {
                sources.Add(addition);
                continue;
            }

            var existing = sources[previous];
            if (existing.Snapshot.Revision != addition.Snapshot.Revision)
            {
                throw new InvalidDataException("The existing Task has a different source revision.");
            }

            sources[previous] = existing with { Coverage = [.. existing.Coverage, .. addition.Coverage,], };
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
            var requirement = ClaimRequirement(item.IssueId, item.Revision, item.RequirementKey);
            questions.Add(new(item.IssueId, requirement.Id, item.Question));
        }

        if (_requirements.Any(pair => !_covered.Contains((pair.Key.IssueId, pair.Key.Revision, pair.Value.Id))))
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

    internal static bool SameIntent(TaskDefinition first, TaskDefinition second)
    {
        return first.TargetBranch == second.TargetBranch && Intent(first) == Intent(second);
    }

    private static string Intent(TaskDefinition definition)
    {
        var builder = new StringBuilder();
        Append(builder, [definition.Kind,]);
        Append(builder, [definition.Objective,]);
        Append(builder, [definition.Deliverable,]);
        Append(builder, definition.Scope);
        Append(builder, definition.Constraints);
        Append(builder, definition.AcceptanceCriteria.Select(CriterionIntent));
        return builder.ToString();
    }

    private static string CriterionIntent(TaskCriterion criterion)
    {
        var builder = new StringBuilder();
        Append(builder, [criterion.Outcome,]);
        Append(builder, [criterion.Proof,]);
        return builder.ToString();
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

    private static void ValidateTextList(IReadOnlyList<string> values)
    {
        if (HasUniqueText(values))
        {
            return;
        }

        throw new InvalidDataException("The Task scope or constraints are incomplete.");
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