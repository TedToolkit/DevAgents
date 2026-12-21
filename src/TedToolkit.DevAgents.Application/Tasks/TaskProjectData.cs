// -----------------------------------------------------------------------
// <copyright file="TaskProjectData.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Issues;

namespace TedToolkit.DevAgents.Application.Tasks;

public sealed record TaskProjectData(int SchemaVersion, Guid WorkspaceId, RepositoryIdentity Project, long Revision,
    IReadOnlyList<PreparedTask> Tasks, IReadOnlyList<TaskPreparation> Preparations, IReadOnlyList<RequirementInventory> Inventories,
    IReadOnlyList<ObservedIssue> IssueSnapshots)
{
    public const int CURRENT_SCHEMA_VERSION = 2;

    public static TaskProjectData Empty(in Guid workspaceId, RepositoryIdentity project)
    {
        return new(CURRENT_SCHEMA_VERSION, workspaceId, project, 0, [], [], [], []);
    }

    internal TaskProjectData WithIssueSnapshots(IReadOnlyList<ObservedIssue> observed)
    {
        var known = IssueSnapshots.Select(item => item.Reference).ToHashSet();
        return this with { IssueSnapshots = [.. IssueSnapshots, .. observed.Where(item => known.Add(item.Reference)),], };
    }

    internal TaskProjectData WithPreparation(TaskPreparation preparation)
    {
        return this with { Preparations = [.. Preparations.Where(item => item.Id != preparation.Id), preparation,], };
    }

    public static void Validate(TaskProjectData data, in Guid workspaceId, RepositoryIdentity project)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.SchemaVersion != CURRENT_SCHEMA_VERSION || data.WorkspaceId != workspaceId || data.Project != project || data.Revision < 0
            || data.Tasks is null || data.Preparations is null || data.Inventories is null || data.IssueSnapshots is null
            || data.Tasks.Any(task => task is null || task.Id == Guid.Empty || task.Number <= 0 || task.Revisions is not { Count: > 0, }
                || task.Revisions.Any(definition => definition is null))
            || data.Tasks.Select(task => task.Id).Distinct().Count() != data.Tasks.Count
            || data.Tasks.Select(task => task.Number).Distinct().Count() != data.Tasks.Count
            || data.Tasks.Any(task => task.QueueOrder <= 0)
            || data.Tasks.Where(task => task.QueueOrder.HasValue).Select(task => task.QueueOrder).Distinct().Count()
                != data.Tasks.Count(task => task.QueueOrder.HasValue))
        {
            throw new InvalidDataException("Task state has an unsupported schema, identity or invalid records.");
        }

        var snapshots = ValidateSnapshots(data);
        var inventories = ValidateInventories(data.Inventories, snapshots);
        var targets = data.Tasks.ToDictionary(task => task.Id, task => task.Current.TargetBranch);
        foreach (var task in data.Tasks)
        {
            ValidateRevisions(task, inventories, targets);
        }

        ValidateCurrentCoverage(data.Tasks);
        ValidatePreparations(data.Preparations, targets.Keys.ToHashSet(), snapshots);
        ValidateReceipts(data, snapshots, inventories);
        TaskAdmission.ValidateGraph(data.Tasks);
    }

    private static Dictionary<TaskIssueSelection, ObservedIssue> ValidateSnapshots(TaskProjectData data)
    {
        var snapshots = new Dictionary<TaskIssueSelection, ObservedIssue>();
        foreach (var snapshot in data.IssueSnapshots)
        {
            if (!ValidSource(data.Project, snapshot) || !snapshots.TryAdd(snapshot.Reference, snapshot))
            {
                throw new InvalidDataException("A persisted Issue snapshot is invalid or duplicated.");
            }
        }

        return snapshots;
    }

    private static Dictionary<TaskIssueSelection, RequirementInventory> ValidateInventories(IReadOnlyList<RequirementInventory> source,
        Dictionary<TaskIssueSelection, ObservedIssue> snapshots)
    {
        var inventories = new Dictionary<TaskIssueSelection, RequirementInventory>();
        foreach (var inventory in source)
        {
            if (inventory is null || inventory.Source is null || !snapshots.ContainsKey(inventory.Source)
                || !inventories.TryAdd(inventory.Source, inventory))
            {
                throw new InvalidDataException("A source inventory has an unknown or repeated Issue revision.");
            }

            ValidateRequirements(inventory.Requirements);
        }

        return inventories;
    }

    internal static void ValidateRequirements(IReadOnlyList<SourceRequirement> requirements)
    {
        if (requirements is { Count: > 0, }
            && requirements.All(item => item is not null && !string.IsNullOrWhiteSpace(item.Id)
                && !string.IsNullOrWhiteSpace(item.Text) && !string.IsNullOrWhiteSpace(item.TargetBranch) && Enum.IsDefined(item.Kind))
            && requirements.Select(item => item.Id).Distinct().Count() == requirements.Count
            && requirements.Select(item => (TaskAdmission.Normalize(item.Text), item.TargetBranch)).Distinct().Count()
                == requirements.Count)
        {
            return;
        }

        throw new InvalidDataException("Source requirements are malformed or duplicated.");
    }

    private static void ValidateRevisions(PreparedTask task,
        Dictionary<TaskIssueSelection, RequirementInventory> inventories, Dictionary<Guid, string> targets)
    {
        TaskDefinition? prior = null;
        foreach (var definition in task.Revisions)
        {
            if (definition is null || definition.Revision != (prior?.Revision ?? 0) + 1)
            {
                throw new InvalidDataException("A persisted Task definition or revision is invalid.");
            }

            ValidateDefinition(definition);
            ValidateSources(definition, inventories);
            ValidatePrerequisites(task.Id, definition.Prerequisites, targets);
            if (prior is not null && !PreservesIntent(prior, definition))
            {
                throw new InvalidDataException("A persisted source-only revision changed an existing Task definition.");
            }

            prior = definition;
        }
    }

    internal static void ValidateDefinition(TaskDefinition definition)
    {
        if (!string.IsNullOrWhiteSpace(definition.Kind) && !string.IsNullOrWhiteSpace(definition.Title)
            && !string.IsNullOrWhiteSpace(definition.Objective) && !string.IsNullOrWhiteSpace(definition.Context)
            && !string.IsNullOrWhiteSpace(definition.Deliverable) && !string.IsNullOrWhiteSpace(definition.TargetBranch)
            && !string.IsNullOrWhiteSpace(definition.PlanningRevision)
            && TaskAdmission.HasUniqueText(definition.Scope)
            && TaskAdmission.HasUniqueText(definition.Constraints)
            && definition.AcceptanceCriteria is { Count: > 0, }
            && definition.AcceptanceCriteria.All(criterion => criterion is not null && !string.IsNullOrWhiteSpace(criterion.Id)
                && !string.IsNullOrWhiteSpace(criterion.Outcome) && !string.IsNullOrWhiteSpace(criterion.Proof)
                && Enum.IsDefined(criterion.Kind))
            && definition.AcceptanceCriteria.Select(item => item.Id).Distinct().Count() == definition.AcceptanceCriteria.Count
            && TaskAdmission.HasUniqueText(definition.AcceptanceCriteria.Select(item => item.Outcome).ToArray())
            && definition.Sources is { Count: > 0, } && definition.Prerequisites is not null)
        {
            return;
        }

        throw new InvalidDataException("A Task definition requires a concrete change scope, target, and verifiable acceptance criteria.");
    }

    private static void ValidateSources(TaskDefinition definition, Dictionary<TaskIssueSelection, RequirementInventory> inventories)
    {
        var criteria = definition.AcceptanceCriteria.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var issueIds = new HashSet<long>();
        var mappedCriteria = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in definition.Sources)
        {
            if (source is null || source.Source is null || !issueIds.Add(source.Source.IssueId)
                || !inventories.TryGetValue(source.Source, out var inventory)
                || source.Coverage is not { Count: > 0, } || source.Coverage.Any(item => item is null)
                || source.Coverage.Select(item => item.RequirementId).Distinct().Count() != source.Coverage.Count)
            {
                throw new InvalidDataException("A persisted Task source association is malformed or repeated.");
            }

            foreach (var coverage in source.Coverage)
            {
                var requirement = inventory.Requirements.SingleOrDefault(item => item.Id == coverage.RequirementId);
                mappedCriteria.UnionWith(ResolveCoverage(requirement, definition.TargetBranch, coverage.CriterionIds, criteria));
            }
        }

        if (mappedCriteria.SetEquals(criteria.Keys))
        {
            return;
        }

        throw new InvalidDataException("A persisted acceptance criterion has no source coverage.");
    }

    internal static string[] ResolveCoverage(SourceRequirement? requirement, string targetBranch, IReadOnlyList<string> keys,
        Dictionary<string, TaskCriterion> criteria)
    {
        if (requirement is null || requirement.TargetBranch != targetBranch || keys is not { Count: > 0, }
            || keys.Distinct(StringComparer.Ordinal).Count() != keys.Count
            || keys.Any(key => key is null || !criteria.ContainsKey(key)))
        {
            throw new InvalidDataException("A source requirement references invalid acceptance criteria or target.");
        }

        var mapped = keys.Select(key => criteria[key]).ToArray();
        var compatible = requirement.Kind == TaskCriterionKind.Frame ? mapped.All(item => item.Kind == TaskCriterionKind.Frame)
            : mapped.Any(item => item.Kind == TaskCriterionKind.Outcome);
        if (!compatible)
        {
            throw new InvalidDataException("An Outcome or Frame requirement has incompatible acceptance coverage.");
        }

        return mapped.Select(item => item.Id).ToArray();
    }

    private static bool ValidSource(RepositoryIdentity project, ObservedIssue? source)
    {
        return source?.Issue is { Id: > 0, Number: > 0, } issue && !string.IsNullOrWhiteSpace(issue.Title)
            && issue.Url is { IsAbsoluteUri: true, } && issue.Assignees?.All(item => item is not null) == true
            && issue.Labels?.All(item => item is not null) == true
            && IssueIntake.Revision(issue, project.RepositoryId) == source.Revision;
    }

    private static void ValidatePrerequisites(in Guid taskId, IReadOnlyList<TaskPrerequisite> prerequisites,
        Dictionary<Guid, string> targets)
    {
        var distinct = new HashSet<(Guid?, string?)>();
        foreach (var prerequisite in prerequisites)
        {
            if (prerequisite is null || string.IsNullOrWhiteSpace(prerequisite.RequiredOutcome)
                || !distinct.Add((prerequisite.TaskId, prerequisite.ExternalIssue))
                || !ValidPrerequisite(taskId, prerequisite, targets))
            {
                throw new InvalidDataException("A persisted Task prerequisite is malformed or repeated.");
            }
        }
    }

    private static bool ValidPrerequisite(in Guid owner, TaskPrerequisite prerequisite, Dictionary<Guid, string> targets)
    {
        return prerequisite.TaskId is { } id
            ? id != owner && targets.TryGetValue(id, out var branch) && prerequisite.ExternalIssue is null
                && !string.IsNullOrWhiteSpace(branch) && prerequisite.TargetBranch == branch
            : prerequisite.ExternalIssue is { } external && TaskAdmission.IsNativeIssueUrl(external);
    }

    private static bool PreservesIntent(TaskDefinition prior, TaskDefinition current)
    {
        return VerifiedTaskAdmission.DefinitionDigest(prior)
            == VerifiedTaskAdmission.DefinitionDigest(current with { Revision = prior.Revision, Sources = prior.Sources, })
            && prior.Sources.All(source => current.Sources.Any(next => PreservesCoverage(source, next)));
    }

    private static bool PreservesCoverage(TaskSource prior, TaskSource next)
    {
        return prior.Source == next.Source
            && prior.Coverage.All(item => next.Coverage.Any(coverage => coverage.RequirementId == item.RequirementId
                && coverage.CriterionIds.SequenceEqual(item.CriterionIds)));
    }

    private static void ValidateCurrentCoverage(IReadOnlyList<PreparedTask> tasks)
    {
        var allocations = new HashSet<(TaskIssueSelection Source, string RequirementId)>();
        var sourceRevisions = new Dictionary<long, string>();
        var intents = new HashSet<(string Target, string Change)>();
        foreach (var task in tasks)
        {
            if (!intents.Add(TaskAdmission.Intent(task.Current)))
            {
                throw new InvalidDataException("Persisted Tasks repeat the same normalized delivery intent.");
            }

            foreach (var source in task.Current.Sources)
            {
                var issueId = source.Source.IssueId;
                var revision = source.Source.Revision;
                if ((!sourceRevisions.TryAdd(issueId, revision) && sourceRevisions[issueId] != revision)
                    || source.Coverage.Any(item => !allocations.Add((source.Source, item.RequirementId))))
                {
                    throw new InvalidDataException("Persisted source revisions or requirement coverage are duplicated.");
                }
            }
        }
    }

    private static void ValidatePreparations(IReadOnlyList<TaskPreparation> preparations, HashSet<Guid> ids,
        Dictionary<TaskIssueSelection, ObservedIssue> snapshots)
    {
        var requests = new HashSet<Guid>();
        foreach (var preparation in preparations)
        {
            if (preparation is null || preparation.Id == Guid.Empty || !requests.Add(preparation.Id)
                || !Enum.IsDefined(preparation.Status) || string.IsNullOrWhiteSpace(preparation.EffectiveTarget)
                || preparation.Sources is not { Count: > 0, }
                || preparation.Sources.Any(item => item is null || !snapshots.ContainsKey(item))
                || preparation.Sources.Select(item => item.IssueId).Distinct().Count() != preparation.Sources.Count
                || preparation.TaskIds?.All(ids.Contains) != true
                || preparation.TaskIds.Distinct().Count() != preparation.TaskIds.Count
                || preparation.Attempts?.Any(item => !ValidAttempt(item)) != false
                || preparation.Questions?.Any(item =>
                    item is null || string.IsNullOrWhiteSpace(item.Question)
                    || preparation.Sources.All(source => source.IssueId != item.IssueId)) != false)
            {
                throw new InvalidDataException("A persisted preparation request is malformed.");
            }
        }
    }

    private static bool ValidAttempt(PreparationAttempt? attempt)
    {
        if (attempt is null || attempt.StartedAt == default || (attempt.Runtime is { } runtime && !Enum.IsDefined(runtime))
            || attempt.Targets?.Any(target => target is null || string.IsNullOrWhiteSpace(target.Branch)
                || string.IsNullOrWhiteSpace(target.Revision)) == true
            || attempt.ToolCalls?.Any(call => call is null || string.IsNullOrWhiteSpace(call.Server)
                || string.IsNullOrWhiteSpace(call.Tool) || !Enum.IsDefined(call.Status)) == true)
        {
            return false;
        }

        if (attempt.Targets is { } targets
            && targets.Select(target => target.Branch).Distinct(StringComparer.Ordinal).Count() != targets.Count)
        {
            return false;
        }

        if (attempt.StructuredProposal is not { } proposal)
        {
            return true;
        }

        try
        {
            using var document = JsonDocument.Parse(proposal);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static void ValidateReceipts(TaskProjectData data, Dictionary<TaskIssueSelection, ObservedIssue> snapshots,
        Dictionary<TaskIssueSelection, RequirementInventory> inventories)
    {
        var tasks = data.Tasks.ToDictionary(task => task.Id);
        var receiptIds = new HashSet<Guid>();
        var verifiedRevisions = new HashSet<(Guid TaskId, int Revision)>();
        var verifiedInventories = new HashSet<TaskIssueSelection>();
        foreach (var preparation in data.Preparations)
        {
            foreach (var receipt in preparation.Receipts ?? [])
            {
                ValidateReceipt(data, preparation, receipt, receiptIds, tasks, verifiedRevisions);
                ValidateSourceEvidence(receipt, snapshots, inventories, verifiedInventories);
            }

            if (preparation.Status == PreparationStatus.Prepared)
            {
                ValidatePrepared(preparation, inventories, tasks);
            }
        }

        if (verifiedInventories.Count == inventories.Count
            && data.Tasks.All(task => task.Revisions.All(definition => verifiedRevisions.Contains((task.Id, definition.Revision)))))
        {
            return;
        }

        throw new InvalidDataException("A Task revision or source inventory has no verified preparation receipt.");
    }

    private static void ValidateReceipt(TaskProjectData data, TaskPreparation preparation, PreparationReceipt receipt,
        HashSet<Guid> receiptIds, Dictionary<Guid, PreparedTask> tasks, HashSet<(Guid TaskId, int Revision)> verifiedRevisions)
    {
        if (receipt is null || receipt.SchemaVersion != CURRENT_SCHEMA_VERSION || receipt.Id == Guid.Empty || !receiptIds.Add(receipt.Id)
            || receipt.RequestId != preparation.Id || receipt.WorkspaceId != data.WorkspaceId || receipt.Project != data.Project
            || receipt.VerifiedAt == default || receipt.Sources?.Any(item => item?.Source is null) != false
            || !receipt.Sources.Select(item => item.Source).SequenceEqual(VerifiedTaskAdmission.Ordered(preparation.Sources))
            || receipt.Targets is not { Count: > 0, } || receipt.Targets.Any(item => item is null
                || string.IsNullOrWhiteSpace(item.Branch) || string.IsNullOrWhiteSpace(item.Revision))
            || receipt.Targets.Select(item => item.Branch).Distinct(StringComparer.Ordinal).Count() != receipt.Targets.Count
            || receipt.TaskRevisions is null)
        {
            throw new InvalidDataException("A preparation receipt has an invalid identity or input context.");
        }

        var planner = receipt.AttemptDigest is not null;
        if ((planner && !preparation.Attempts.Any(attempt => MatchesAttempt(attempt, receipt)))
            || (!planner && receipt.TaskRevisions.Count == 0))
        {
            throw new InvalidDataException("A preparation receipt has invalid verified checks or proposal binding.");
        }

        var referenced = new HashSet<(Guid, int)>();
        foreach (var reference in receipt.TaskRevisions)
        {
            if (reference is null || !tasks.TryGetValue(reference.TaskId, out var task)
                || !referenced.Add((reference.TaskId, reference.DefinitionRevision)))
            {
                throw new InvalidDataException("A preparation receipt refers to an unknown or repeated Task revision.");
            }

            var definition = task.Revisions.SingleOrDefault(item => item.Revision == reference.DefinitionRevision);
            if (definition is null || reference.DefinitionDigest != VerifiedTaskAdmission.DefinitionDigest(definition)
                || !definition.Sources.Any(source => preparation.Sources.Contains(source.Source))
                || !receipt.Targets.Any(target => target.Branch == definition.TargetBranch
                    && target.Revision == definition.PlanningRevision))
            {
                throw new InvalidDataException("A preparation receipt does not bind to its Task definition and source revision.");
            }

            verifiedRevisions.Add((task.Id, definition.Revision));
        }
    }

    private static bool MatchesAttempt(PreparationAttempt attempt, PreparationReceipt receipt)
    {
        return attempt.StructuredProposal is not null && VerifiedTaskAdmission.AttemptDigest(attempt) == receipt.AttemptDigest
            && attempt.Diagnostic is null
            && attempt.ToolCalls?.Any(call => call.Server == "passenger" && call.Status == AgentRunStatus.Completed) == true
            && attempt.Targets?.OrderBy(item => item.Branch, StringComparer.Ordinal).SequenceEqual(receipt.Targets) == true;
    }

    private static void ValidatePrepared(TaskPreparation preparation,
        Dictionary<TaskIssueSelection, RequirementInventory> inventories, Dictionary<Guid, PreparedTask> tasks)
    {
        if (preparation.Receipts is not { Count: > 0, } || preparation.Questions.Count != 0
            || preparation.TaskIds.Count == 0
            || !preparation.TaskIds.ToHashSet().SetEquals(preparation.Receipts[^1].TaskRevisions.Select(item => item.TaskId)))
        {
            throw new InvalidDataException("A prepared request must have complete verified Task references and no unresolved questions.");
        }

        var definitions = preparation.Receipts[^1].TaskRevisions.Select(reference => tasks[reference.TaskId].Revisions
            .Single(item => item.Revision == reference.DefinitionRevision));
        if (CoversRequirements(preparation.Sources, definitions, inventories))
        {
            return;
        }

        throw new InvalidDataException("A prepared request has unallocated requirements in its verified Task revisions.");
    }

    internal static bool CoversRequirements(IReadOnlyList<TaskIssueSelection> sources, IEnumerable<TaskDefinition> definitions,
        IReadOnlyDictionary<TaskIssueSelection, RequirementInventory> inventories)
    {
        var covered = Allocations(definitions);
        return sources.All(source => inventories.TryGetValue(source, out var inventory)
            && inventory.Requirements.All(item => covered.Contains((source, item.Id))));
    }

    internal static HashSet<(TaskIssueSelection Source, string RequirementId)> Allocations(IEnumerable<TaskDefinition> definitions)
    {
        return definitions.SelectMany(definition => definition.Sources)
            .SelectMany(source => source.Coverage.Select(item => (source.Source, item.RequirementId))).ToHashSet();
    }

    internal static bool MatchesTarget(TaskDefinition definition, IReadOnlyDictionary<string, string> targets)
    {
        return targets.TryGetValue(definition.TargetBranch, out var revision) && revision == definition.PlanningRevision;
    }

    private static void ValidateSourceEvidence(PreparationReceipt receipt, Dictionary<TaskIssueSelection, ObservedIssue> snapshots,
        Dictionary<TaskIssueSelection, RequirementInventory> inventories, HashSet<TaskIssueSelection> verified)
    {
        foreach (var reference in receipt.Sources)
        {
            if (!snapshots.TryGetValue(reference.Source, out var snapshot)
                || VerifiedTaskAdmission.SnapshotDigest(snapshot) != reference.SnapshotDigest)
            {
                throw new InvalidDataException("A preparation receipt does not bind to its immutable Issue snapshot.");
            }

            if (!inventories.TryGetValue(reference.Source, out var inventory))
            {
                if (reference.InventoryDigest is not null)
                {
                    throw new InvalidDataException("A preparation receipt identifies an unknown source inventory.");
                }

                continue;
            }

            if (VerifiedTaskAdmission.InventoryDigest(inventory) != reference.InventoryDigest)
            {
                throw new InvalidDataException("A preparation receipt does not bind to its frozen source inventory.");
            }

            verified.Add(reference.Source);
        }
    }
}