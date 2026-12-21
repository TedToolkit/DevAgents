using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Tasks;

public sealed class VerifiedTaskAdmission
{
    private readonly string _priorDigest;

    private readonly byte[] _snapshot;

    private VerifiedTaskAdmission(TaskProjectData data, string priorDigest)
    {
        _snapshot = JsonSerializer.SerializeToUtf8Bytes(data, PlannerJsonContext.Default.TaskProjectData);
        _priorDigest = priorDigest;
    }

    public TaskProjectData Materialize()
    {
        return JsonSerializer.Deserialize(_snapshot, PlannerJsonContext.Default.TaskProjectData)
            ?? throw new InvalidDataException("Verified Task state could not be reconstructed.");
    }

    internal static VerifiedTaskAdmission Create(TaskProjectData previous, TaskProjectData candidate, TaskPreparation preparation,
        TaskWorkspaceContext context, IReadOnlyDictionary<string, string> targets, bool plannerResult, in DateTimeOffset verifiedAt)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(candidate);
        if (candidate.Revision != previous.Revision || candidate.WorkspaceId != context.WorkspaceId
            || candidate.Project != context.Registration.Identity || !SameSources(preparation.Sources, context.Sources))
        {
            throw new InvalidDataException("The admission does not belong to its verified preparation context.");
        }

        ValidateNewRevisions(previous, candidate, preparation, targets);
        if (!PreservesInventories(previous, candidate))
        {
            throw new InvalidDataException("Preparation changed a frozen source requirement inventory.");
        }

        var references = candidate.Tasks.Where(task => preparation.TaskIds.Contains(task.Id)
                && targets.TryGetValue(task.Current.TargetBranch, out var target) && target == task.Current.PlanningRevision)
            .Select(task => new PreparationTaskRevision(task.Id, task.Current.Revision, DefinitionDigest(task.Current))).ToArray();
        var attempt = plannerResult && preparation.Attempts.Count > 0 ? preparation.Attempts[^1] : null;
        var proposal = attempt?.StructuredProposal;
        if ((plannerResult && proposal is null) || (!plannerResult && references.Length == 0))
        {
            throw new InvalidDataException("Verified preparation requires an accepted Planner result or current existing coverage.");
        }

        var sources = Selection(preparation.Sources);
        var inventories = candidate.Inventories.Where(item => sources.Contains(new(item.Source.Issue.Id, item.Source.Revision)))
            .Select(item => new PreparationInventoryRevision(item.Source.Issue.Id, item.Source.Revision, InventoryDigest(item))).ToArray();
        var proof = new PreparationReceipt(1, Guid.NewGuid(), preparation.Id, context.WorkspaceId, context.Registration.Identity,
            verifiedAt, sources,
            targets.OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => new PreparationTarget(item.Key, item.Value)).ToArray(),
            proposal is null ? null : ProposalDigest(proposal), attempt is null ? null : AttemptDigest(attempt), references,
            inventories, Checks(plannerResult, references.Length > 0));
        var existing = previous.Preparations.SingleOrDefault(item => item.Id == preparation.Id)?.Receipts ?? [];
        var accepted = preparation with { Receipts = [.. existing, proof,], };
        var data = candidate with
        {
            Preparations = [.. candidate.Preparations.Where(item => item.Id != preparation.Id), accepted,],
        };
        TaskProjectData.Validate(data, context.WorkspaceId, context.Registration.Identity);
        return new(data, StateDigest(previous));
    }

    public void VerifyPrior(TaskProjectData current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (_priorDigest == StateDigest(current))
        {
            return;
        }

        throw new InvalidOperationException("The verified admission no longer matches the prior Task document.");
    }

    public static void ValidateNonAdmission(TaskProjectData current, TaskProjectData updated)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(updated);
        if (current.Tasks.Count == updated.Tasks.Count && !current.Tasks.Any(task =>
                updated.Tasks.All(next => !SameRevisions(task, next)))
            && current.Inventories.Count == updated.Inventories.Count && PreservesInventories(current, updated)
            && !current.Preparations.Any(request => updated.Preparations.All(next => !PreservesRequest(request, next)))
            && !updated.Preparations.Any(request => current.Preparations.All(previous => previous.Id != request.Id)
                && (request.Receipts is { Count: > 0, } || request.Status == PreparationStatus.Prepared)))
        {
            return;
        }

        throw new InvalidOperationException("New or changed Task revisions and verified receipts require a validated admission.");
    }

    public static string DefinitionDigest(TaskDefinition definition)
    {
        return Digest(JsonSerializer.SerializeToUtf8Bytes(definition, PlannerJsonContext.Default.TaskDefinition));
    }

    internal static string ProposalDigest(string proposal)
    {
        return Digest(Encoding.UTF8.GetBytes(proposal));
    }

    internal static PreparationCheck[] Checks(bool plannerResult, bool admittedTasks)
    {
        return [PreparationCheck.SourceAuthority, PreparationCheck.TargetContext, PreparationCheck.Coverage,
            PreparationCheck.UniqueIdentityAndIntent, PreparationCheck.PrerequisiteGraph,
            admittedTasks ? PreparationCheck.AtomicAdmission : PreparationCheck.AtomicPreparation,
            plannerResult ? PreparationCheck.StructuredPlannerResult : PreparationCheck.ExistingCoverage,];
    }

    internal static string AttemptDigest(PreparationAttempt attempt)
    {
        return Digest(JsonSerializer.SerializeToUtf8Bytes(attempt, PlannerJsonContext.Default.PreparationAttempt));
    }

    internal static string InventoryDigest(RequirementInventory inventory)
    {
        return Digest(JsonSerializer.SerializeToUtf8Bytes(inventory, PlannerJsonContext.Default.RequirementInventory));
    }

    internal static TaskIssueSelection[] Selection(IReadOnlyList<ObservedIssue> sources)
    {
        return sources.OrderBy(source => source.Issue.Id).Select(source => new TaskIssueSelection(source.Issue.Id, source.Revision))
            .ToArray();
    }

    private static bool SameSources(IReadOnlyList<ObservedIssue> first, IReadOnlyList<ObservedIssue> second)
    {
        return Selection(first).SequenceEqual(Selection(second));
    }

    private static void ValidateNewRevisions(TaskProjectData previous, TaskProjectData candidate, TaskPreparation preparation,
        IReadOnlyDictionary<string, string> targets)
    {
        if (previous.Tasks.Any(task => candidate.Tasks.All(next => next.Id != task.Id)))
        {
            throw new InvalidDataException("Preparation cannot remove existing Tasks.");
        }

        var selected = preparation.Sources.Select(source => (source.Issue.Id, source.Revision)).ToHashSet();
        foreach (var task in candidate.Tasks)
        {
            var prior = previous.Tasks.FirstOrDefault(item => item.Id == task.Id);
            if (prior is not null && !PreservesRevisionPrefix(prior, task))
            {
                throw new InvalidDataException("Preparation changed an immutable Task revision.");
            }

            var count = prior?.Revisions.Count ?? 0;
            if (task.Revisions.Count == count)
            {
                continue;
            }

            if (task.Revisions.Count != count + 1 || !preparation.TaskIds.Contains(task.Id)
                || !targets.TryGetValue(task.Current.TargetBranch, out var target) || target != task.Current.PlanningRevision)
            {
                throw new InvalidDataException("The new Task revision has no current verified target or preparation reference.");
            }

            var added = task.Current.Sources.Where(source => prior?.Current.Sources.Any(old =>
                old.Snapshot.Issue.Id == source.Snapshot.Issue.Id && old.Snapshot.Revision == source.Snapshot.Revision
                && old.Coverage.Count == source.Coverage.Count) != true).ToArray();
            if (added.Length == 0 || added.Any(source => !selected.Contains((source.Snapshot.Issue.Id, source.Snapshot.Revision))))
            {
                throw new InvalidDataException("A new Task revision assigns coverage beyond its authorized source revisions.");
            }
        }
    }

    private static bool PreservesRevisionPrefix(PreparedTask previous, PreparedTask next)
    {
        return previous.Id == next.Id && previous.Number == next.Number && previous.Revisions.Count <= next.Revisions.Count
            && previous.Revisions.Select(DefinitionDigest)
                .SequenceEqual(next.Revisions.Take(previous.Revisions.Count).Select(DefinitionDigest));
    }

    private static bool SameRevisions(PreparedTask previous, PreparedTask next)
    {
        return previous.Revisions.Count == next.Revisions.Count && PreservesRevisionPrefix(previous, next);
    }

    private static bool PreservesInventories(TaskProjectData previous, TaskProjectData next)
    {
        return previous.Inventories.Select(InventoryDigest)
            .SequenceEqual(next.Inventories.Take(previous.Inventories.Count).Select(InventoryDigest));
    }

    private static bool PreservesRequest(TaskPreparation previous, TaskPreparation next)
    {
        return previous.Id == next.Id && (previous.Receipts ?? []).Select(ReceiptDigest)
            .SequenceEqual((next.Receipts ?? []).Select(ReceiptDigest)) && PreservesAttempts(previous.Attempts, next.Attempts)
            && (next.Status != PreparationStatus.Prepared || previous.Status == PreparationStatus.Prepared);
    }

    private static bool PreservesAttempts(IReadOnlyList<PreparationAttempt> previous, IReadOnlyList<PreparationAttempt> next)
    {
        if (next.Count < previous.Count)
        {
            return false;
        }

        for (var index = 0; index < previous.Count; index++)
        {
            var prior = previous[index];
            var current = next[index];
            if (index == previous.Count - 1 && prior.StructuredProposal is null)
            {
                current = current with { StructuredProposal = null, };
            }

            if (AttemptDigest(prior) != AttemptDigest(current))
            {
                return false;
            }
        }

        return true;
    }

    private static string ReceiptDigest(PreparationReceipt receipt)
    {
        return Digest(JsonSerializer.SerializeToUtf8Bytes(receipt, PlannerJsonContext.Default.PreparationReceipt));
    }

    private static string StateDigest(TaskProjectData data)
    {
        return Digest(JsonSerializer.SerializeToUtf8Bytes(data, PlannerJsonContext.Default.TaskProjectData));
    }

    private static string Digest(byte[] bytes)
    {
        return Convert.ToHexString(SHA256.HashData(bytes));
    }
}