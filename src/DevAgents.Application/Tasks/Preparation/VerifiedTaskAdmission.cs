// -----------------------------------------------------------------------
// <copyright file="VerifiedTaskAdmission.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text.Json;

using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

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
        TaskWorkspaceContext context, IReadOnlyDictionary<string, string> targets, bool plannerResult, in DateTimeOffset verifiedAt,
        IReadOnlyList<IssueDefinition>? definitions = null)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(candidate);
        if (candidate.Revision != previous.Revision || candidate.WorkspaceId != context.Registration.ProjectStateId
            || candidate.Project != context.Registration.Identity
            || !preparation.Sources.ToHashSet().SetEquals(context.Sources.Select(item => item.Reference)))
        {
            throw new InvalidDataException("The admission does not belong to its verified preparation context.");
        }

        var definitionReferences = definitions?.ToDictionary(item => item.Source, IssueDefinitionPlanning.Reference);
        ValidateNewRevisions(previous, candidate, preparation, targets, definitionReferences);
        if (!PreservesPrefix(previous.Inventories, candidate.Inventories, InventoryDigest)
            || candidate.IssueSnapshots.Count != previous.IssueSnapshots.Count
            || !PreservesPrefix(previous.IssueSnapshots, candidate.IssueSnapshots, SnapshotDigest)
            || !PreservesRevisionReceipts(previous, candidate))
        {
            throw new InvalidDataException("Preparation changed an immutable Issue snapshot or frozen source requirement inventory.");
        }

        var references = candidate.Tasks.Where(task => preparation.TaskIds.Contains(task.Id)
                && TaskProjectData.MatchesTarget(task.Current, targets))
            .Select(task => new PreparationTaskRevision(task.Id, task.Current.Revision, DefinitionDigest(task.Current))).ToArray();
        var attempt = plannerResult && preparation.Attempts.Count > 0 ? preparation.Attempts[^1] : null;
        if ((plannerResult && attempt?.StructuredProposal is null) || (!plannerResult && references.Length == 0))
        {
            throw new InvalidDataException("Verified preparation requires an accepted Planner result or current existing coverage.");
        }

        var snapshots = candidate.IssueSnapshots.ToDictionary(item => item.Reference);
        var inventories = candidate.Inventories.ToDictionary(item => item.Source);
        var sources = Ordered(preparation.Sources).Select(source => new PreparationSourceRevision(source,
            SnapshotDigest(snapshots[source]), inventories.TryGetValue(source, out var inventory) ? InventoryDigest(inventory) : null,
            definitionReferences?.GetValueOrDefault(source)))
            .ToArray();
        var proof = new PreparationReceipt(TaskProjectData.CURRENT_SCHEMA_VERSION, Guid.NewGuid(), preparation.Id,
            context.Registration.ProjectStateId, context.Registration.Identity,
            verifiedAt, sources,
            targets.OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => new PreparationTarget(item.Key, item.Value)).ToArray(),
            attempt is null ? null : AttemptDigest(attempt), references);
        var existing = previous.Preparations.SingleOrDefault(item => item.Id == preparation.Id)?.Receipts ?? [];
        var data = candidate.WithPreparation(preparation with { Receipts = [.. existing, proof,], });
        TaskProjectData.Validate(data, context.Registration.ProjectStateId, context.Registration.Identity);
        return new(data, StateDigest(previous));
    }

    internal static VerifiedTaskAdmission CreateRevision(TaskProjectData previous, PreparedTask task, TaskRevisionDraft draft,
        OwnerApprovalReceipt approval)
    {
        if (previous.Project != draft.Scope.Project
            || draft.Scope.TaskId != task.Id || draft.Scope.PreparationId is not null || draft.Scope.IssueId is not null
            || task.Current.Revision != draft.PreviousRevision || approval.ProposalId == Guid.Empty || approval.Revision <= 0
            || draft.LegacyTaskIds is not null || draft.PayloadDigest != TaskRevisionProof.PayloadDigest(draft)
            || !approval.Approves(draft.Scope, AgentEffect.ReviseTaskDefinition, draft.PayloadDigest, draft.ContextDigest))
        {
            throw new InvalidOperationException("The verified Task revision requires an exact owner approval.");
        }

        TaskProjectData.ValidateRevisionCandidate(previous, task, draft.Definition);
        TaskRevisionProof.ValidateAttempt(draft);
        var receipt = new TaskRevisionReceipt(draft.Scope, approval.ProposalId, approval.Revision, draft.PreviousRevision,
            draft.Definition.Revision, DefinitionDigest(task.Current), DefinitionDigest(draft.Definition), draft.PayloadDigest,
            draft.ContextDigest, approval.ApprovedAt, draft.Attempt);
        var candidate = previous with
        {
            Tasks = previous.Tasks.Select(item => item.Id == task.Id
                ? item with { Revisions = [.. item.Revisions, draft.Definition,], }
                : item).ToArray(),
            RevisionReceipts = [.. previous.RevisionReceipts ?? [], receipt,],
        };
        TaskProjectData.Validate(candidate, previous.WorkspaceId, previous.Project);
        return new(candidate, StateDigest(previous));
    }

    internal static bool CanCoalesceHumanDraft(TaskProjectData data, PreparedTask task)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(task);
        var revision = task.Current.Revision;
        if (task.QueueOrder is not null || task.ControlHistory is { Count: > 0, })
        {
            return false;
        }

        if (task.WorkflowRevisions?.Any(rev => rev.DefinitionRevision == revision) == true)
        {
            return false;
        }

        var hasHumanReceipt = data.RevisionReceipts?.Any(receipt =>
            receipt.HumanEdited && receipt.Scope.TaskId == task.Id && receipt.DefinitionRevision == revision) == true;
        if (!hasHumanReceipt)
        {
            return false;
        }

        return data.Preparations.All(prep =>
            prep.Receipts?.All(receipt =>
                receipt.TaskRevisions.All(tr => tr.TaskId != task.Id || tr.DefinitionRevision != revision)) != false);
    }

    internal static VerifiedTaskAdmission CreateHumanRevision(TaskProjectData previous, PreparedTask task, TaskDefinition definition,
        ChatContext scope, string contextDigest, in DateTimeOffset editedAt, bool inPlaceDraft = false)
    {
        if (scope.Project != previous.Project || scope.WorkspaceId != previous.WorkspaceId || scope.TaskId != task.Id
            || scope.IssueId is not null || scope.PreparationId is not null)
        {
            throw new InvalidOperationException("The owner edit does not identify its owning Task.");
        }

        var coalesce = inPlaceDraft && CanCoalesceHumanDraft(previous, task);
        TaskDefinitionEditing.ValidateHumanRevision(task.Current, definition, preserveRevision: coalesce);
        if (coalesce)
        {
            if (definition.Revision != task.Current.Revision)
            {
                throw new InvalidDataException("An in-place draft edit must preserve the current Task revision.");
            }

            TaskProjectData.ValidateDefinition(definition);
            var existingReceipt = previous.RevisionReceipts?.SingleOrDefault(receipt =>
                receipt.HumanEdited && receipt.Scope.TaskId == task.Id && receipt.DefinitionRevision == definition.Revision)
                ?? throw new InvalidOperationException("The draft Task revision receipt is missing.");
            var updatedReceipt = existingReceipt with
            {
                DefinitionDigest = DefinitionDigest(definition),
                ContextDigest = contextDigest,
                ApprovedAt = editedAt,
                PayloadDigest = "",
            };
            updatedReceipt = updatedReceipt with { PayloadDigest = TaskRevisionProof.ReceiptDigest(updatedReceipt), };
            var updatedCandidate = previous with
            {
                Tasks = previous.Tasks.Select(item => item.Id == task.Id
                    ? item with { Revisions = [.. item.Revisions.Take(item.Revisions.Count - 1), definition,], }
                    : item).ToArray(),
                RevisionReceipts = previous.RevisionReceipts!.Select(receipt =>
                    ReferenceEquals(receipt, existingReceipt) ? updatedReceipt : receipt).ToArray(),
            };
            TaskProjectData.Validate(updatedCandidate, previous.WorkspaceId, previous.Project);
            return new(updatedCandidate, StateDigest(previous));
        }

        TaskProjectData.ValidateRevisionCandidate(previous, task, definition, isHumanEdited: true);
        var receipt = new TaskRevisionReceipt(scope, Guid.Empty, 0, task.Current.Revision, definition.Revision,
            DefinitionDigest(task.Current), DefinitionDigest(definition), "", contextDigest, editedAt, null, HumanEdited: true);
        receipt = receipt with { PayloadDigest = TaskRevisionProof.ReceiptDigest(receipt), };
        var candidate = previous with
        {
            Tasks = previous.Tasks.Select(item => item.Id == task.Id
                ? item with { Revisions = [.. item.Revisions, definition,], }
                : item).ToArray(),
            RevisionReceipts = [.. previous.RevisionReceipts ?? [], receipt,],
        };
        TaskProjectData.Validate(candidate, previous.WorkspaceId, previous.Project);
        return new(candidate, StateDigest(previous));
    }

    internal static VerifiedTaskAdmission CreateManualTask(TaskProjectData previous, TaskDefinition definition, ChatContext scope,
        string contextDigest, in DateTimeOffset createdAt)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(definition);
        if (scope.Project != previous.Project || scope.WorkspaceId != previous.WorkspaceId || scope.IssueId is not null
            || scope.PreparationId is not null || !definition.IsManual || definition.Revision != 1)
        {
            throw new InvalidOperationException("The manual Task does not belong to its owning Project.");
        }

        TaskProjectData.ValidateDefinition(definition);
        var nextId = checked(previous.TaskHighWater + 1);
        var task = new PreparedTask(nextId, [definition,], null);
        var taskScope = scope with { TaskId = nextId, };
        var receipt = new TaskRevisionReceipt(taskScope, Guid.Empty, 0, 0, 1, "", DefinitionDigest(definition), "", contextDigest,
            createdAt, null, HumanEdited: true);
        receipt = receipt with { PayloadDigest = TaskRevisionProof.ReceiptDigest(receipt), };
        var candidate = previous with
        {
            TaskHighWater = nextId,
            Tasks = [.. previous.Tasks, task,],
            RevisionReceipts = [.. previous.RevisionReceipts ?? [], receipt,],
        };
        TaskProjectData.Validate(candidate, previous.WorkspaceId, previous.Project);
        return new(candidate, StateDigest(previous));
    }

    internal static VerifiedTaskAdmission CreateFallbackDraftTasks(TaskProjectData previous, IReadOnlyList<TaskDefinition> drafts,
        TaskPreparation preparation, ChatContext scope, string contextDigest, in DateTimeOffset createdAt)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(drafts);
        ArgumentNullException.ThrowIfNull(preparation);
        if (drafts.Count == 0 || scope.Project != previous.Project || scope.WorkspaceId != previous.WorkspaceId
            || scope.IssueId is not null || scope.PreparationId is not null)
        {
            throw new InvalidOperationException("Fallback draft Tasks require at least one draft in the owning Project.");
        }

        var existingIntents = previous.Tasks
            .Where(task => !(task.Current.IsManual && string.IsNullOrWhiteSpace(task.Current.Objective)))
            .Select(task => TaskAdmission.Intent(task.Current))
            .ToHashSet();

        var nextId = previous.TaskHighWater;
        var createdTasks = new List<PreparedTask>(drafts.Count);
        var createdReceipts = new List<TaskRevisionReceipt>(drafts.Count);
        var createdIds = new List<int>(drafts.Count);

        foreach (var rawDraft in drafts)
        {
            nextId = checked(nextId + 1);
            var draft = rawDraft with
            {
                Revision = 1,
                IsManual = true,
                Sources = [],
                Prerequisites = [],
                ConfirmationItems = rawDraft.ConfirmationItems is { Count: > 0, } items
                    ? items
                    : [new("Task requires review before entering workflow.",
                        "Review and complete the missing fields, then confirm.", nameof(TaskDefinition.Objective)),],
            };

            if (!string.IsNullOrWhiteSpace(draft.Objective))
            {
                var intent = TaskAdmission.Intent(draft);
                if (!existingIntents.Add(intent))
                {
                    draft = draft with { Objective = $"{draft.Objective} (draft #{nextId})", };
                    existingIntents.Add(TaskAdmission.Intent(draft));
                }
            }

            TaskProjectData.ValidateDefinition(draft);
            var task = new PreparedTask(nextId, [draft,], null);
            var taskScope = scope with { TaskId = nextId, };
            var receipt = new TaskRevisionReceipt(taskScope, Guid.Empty, 0, 0, 1, "", DefinitionDigest(draft), "", contextDigest,
                createdAt, null, HumanEdited: true);
            receipt = receipt with { PayloadDigest = TaskRevisionProof.ReceiptDigest(receipt), };
            createdTasks.Add(task);
            createdReceipts.Add(receipt);
            createdIds.Add(nextId);
        }

        var updatedPreparation = preparation with
        {
            Status = PreparationStatus.NeedsInput,
            TaskIds = [.. preparation.TaskIds, .. createdIds.Where(id => !preparation.TaskIds.Contains(id)),],
        };
        var candidate = (previous with
        {
            TaskHighWater = nextId,
            Tasks = [.. previous.Tasks, .. createdTasks,],
            RevisionReceipts = [.. previous.RevisionReceipts ?? [], .. createdReceipts,],
        }).WithPreparation(updatedPreparation);
        TaskProjectData.Validate(candidate, previous.WorkspaceId, previous.Project);
        return new(candidate, StateDigest(previous));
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
        if (current.TaskHighWater == updated.TaskHighWater && current.Tasks.Count == updated.Tasks.Count && current.Tasks.All(task =>
                updated.Tasks.Any(next => SameRevisions(task, next)))
            && current.Inventories.Count == updated.Inventories.Count
            && PreservesPrefix(current.Inventories, updated.Inventories, InventoryDigest)
            && PreservesPrefix(current.IssueSnapshots, updated.IssueSnapshots, SnapshotDigest)
            && PreservesRevisionReceipts(current, updated)
            && current.Preparations.All(request => updated.Preparations.Any(next => PreservesRequest(request, next)))
            && updated.Preparations.All(request => current.Preparations.Any(previous => previous.Id == request.Id)
                || (request.Receipts is not { Count: > 0, } && request.Status != PreparationStatus.Prepared)))
        {
            return;
        }

        throw new InvalidOperationException("New or changed Task revisions and verified receipts require a validated admission.");
    }

    public static string DefinitionDigest(TaskDefinition definition, IReadOnlyDictionary<int, Guid>? legacyTaskIds = null)
    {
        return Digest(LegacyTaskState.SerializeDefinition(definition, legacyTaskIds));
    }

    internal static string AttemptDigest(PreparationAttempt attempt)
    {
        return Digest(JsonSerializer.SerializeToUtf8Bytes(attempt, PlannerJsonContext.Default.PreparationAttempt));
    }

    internal static string InventoryDigest(RequirementInventory inventory)
    {
        return Digest(JsonSerializer.SerializeToUtf8Bytes(inventory, PlannerJsonContext.Default.RequirementInventory));
    }

    internal static string SnapshotDigest(ObservedIssue snapshot)
    {
        return Digest(JsonSerializer.SerializeToUtf8Bytes(snapshot, PlannerJsonContext.Default.ObservedIssue));
    }

    internal static TaskIssueSelection[] Ordered(IReadOnlyList<TaskIssueSelection> sources)
    {
        return sources.OrderBy(source => source.IssueId).ToArray();
    }

    private static void ValidateNewRevisions(TaskProjectData previous, TaskProjectData candidate, TaskPreparation preparation,
        IReadOnlyDictionary<string, string> targets, Dictionary<TaskIssueSelection, IssueDefinitionReference>? definitions)
    {
        if (candidate.TaskHighWater < previous.TaskHighWater
            || candidate.Tasks.Any(task => task.Id <= previous.TaskHighWater && previous.Tasks.All(prior => prior.Id != task.Id))
            || previous.Tasks.Any(task => candidate.Tasks.All(next => next.Id != task.Id)))
        {
            throw new InvalidDataException("Preparation cannot remove existing Tasks.");
        }

        var selected = preparation.Sources.ToHashSet();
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
                || !TaskProjectData.MatchesTarget(task.Current, targets))
            {
                throw new InvalidDataException("The new Task revision has no current verified target or preparation reference.");
            }

            var added = task.Current.Sources.Where(source => prior?.Current.Sources.Any(old =>
                old.Source == source.Source
                && old.Coverage.Count == source.Coverage.Count) != true).ToArray();
            if (added.Length == 0 || added.Any(source => !selected.Contains(source.Source)))
            {
                throw new InvalidDataException("A new Task revision assigns coverage beyond its authorized source revisions.");
            }

            if (definitions is not null && added.Any(source => !definitions.TryGetValue(source.Source, out var reference)
                    || source.Definition != reference))
            {
                throw new InvalidDataException("A new Task source does not bind to its verified Issue Definition revision.");
            }
        }
    }

    private static bool PreservesRevisionPrefix(PreparedTask previous, PreparedTask next)
    {
        if (previous.Id != next.Id || previous.LegacyId != next.LegacyId)
        {
            return false;
        }

        if (!PreservesPrefix(previous.Revisions, next.Revisions, definition => DefinitionDigest(definition))
            || !(previous.ControlHistory ?? []).SequenceEqual((next.ControlHistory ?? []).Take(previous.ControlHistory?.Count ?? 0)))
        {
            return false;
        }

        return PreservesWorkflowHistory(previous.WorkflowRevisions ?? [], next.WorkflowRevisions ?? []);
    }

    private static bool PreservesWorkflowHistory(
        IReadOnlyList<TaskWorkflowRevision> previous, IReadOnlyList<TaskWorkflowRevision> next)
    {
        if (previous.Count > next.Count)
        {
            return false;
        }

        if (previous.Count == 0)
        {
            return true;
        }

        for (var i = 0; i < previous.Count - 1; i++)
        {
            if (WorkflowDigest(previous[i]) != WorkflowDigest(next[i]))
            {
                return false;
            }
        }

        var prevLatest = previous[^1];
        var nextAtIndex = next[previous.Count - 1];
        return WorkflowDigest(prevLatest) == WorkflowDigest(nextAtIndex)
            || IsValidWorkflowProgression(prevLatest, nextAtIndex);
    }

    private static bool IsValidWorkflowProgression(TaskWorkflowRevision previous, TaskWorkflowRevision next)
    {
        if (previous.Revision != next.Revision || previous.DefinitionRevision != next.DefinitionRevision)
        {
            return false;
        }

        foreach (var prevStage in previous.Stages)
        {
            var nextStage = next.Stages.FirstOrDefault(item => item.Id == prevStage.Id);
            if (nextStage is null || nextStage.Kind != prevStage.Kind
                || !PreservesStageAttempts(prevStage.Attempts, nextStage.Attempts))
            {
                return false;
            }
        }

        foreach (var prevSlice in previous.Slices)
        {
            var nextSlice = next.Slices.FirstOrDefault(item => item.Id == prevSlice.Id);
            if (nextSlice is null || !prevSlice.CriterionIds.SequenceEqual(nextSlice.CriterionIds))
            {
                return false;
            }

            foreach (var prevStage in prevSlice.Stages)
            {
                var nextStage = nextSlice.Stages.FirstOrDefault(item => item.Id == prevStage.Id);
                if (nextStage is null || nextStage.Kind != prevStage.Kind
                    || !PreservesStageAttempts(prevStage.Attempts, nextStage.Attempts))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool PreservesStageAttempts(
        IReadOnlyList<TaskWorkflowAttempt> previous, IReadOnlyList<TaskWorkflowAttempt> next)
    {
        if (previous.Count > next.Count)
        {
            return false;
        }

        for (var i = 0; i < previous.Count; i++)
        {
            var prev = previous[i];
            var curr = next[i];
            if (prev.State != TaskWorkflowAttemptState.Running)
            {
                if (AttemptDigest(prev) != AttemptDigest(curr))
                {
                    return false;
                }

                continue;
            }

            if (prev.Number != curr.Number || prev.Actor != curr.Actor || prev.StartedAt != curr.StartedAt
                || prev.AttemptId != curr.AttemptId)
            {
                return false;
            }
        }

        return true;
    }

    private static string AttemptDigest(TaskWorkflowAttempt attempt)
    {
        return Digest(JsonSerializer.SerializeToUtf8Bytes(attempt, PlannerJsonContext.Default.TaskWorkflowAttempt));
    }

    private static string WorkflowDigest(TaskWorkflowRevision workflow)
    {
        return Digest(JsonSerializer.SerializeToUtf8Bytes(workflow, PlannerJsonContext.Default.TaskWorkflowRevision));
    }

    private static bool SameRevisions(PreparedTask previous, PreparedTask next)
    {
        return previous.Revisions.Count == next.Revisions.Count && PreservesRevisionPrefix(previous, next);
    }

    private static bool PreservesPrefix<T>(IReadOnlyList<T> previous, IReadOnlyList<T> next, Func<T, string> digest)
    {
        return previous.Count <= next.Count && previous.Select(digest).SequenceEqual(next.Take(previous.Count).Select(digest));
    }

    private static bool PreservesRequest(TaskPreparation previous, TaskPreparation next)
    {
        return previous.Id == next.Id && previous.EffectiveTarget == next.EffectiveTarget
            && Ordered(previous.Sources).SequenceEqual(Ordered(next.Sources)) && (previous.Receipts ?? []).Select(ReceiptDigest)
            .SequenceEqual((next.Receipts ?? []).Select(ReceiptDigest)) && PreservesAttempts(previous.Attempts, next.Attempts)
            && PreservesInputAttempts(previous.InputAttempts ?? [], next.InputAttempts ?? [])
            && PreservesPrefix(previous.Clarifications ?? [], next.Clarifications ?? [], TaskRevisionProof.ClarificationDigest)
            && (next.Status != PreparationStatus.Prepared || previous.Status == PreparationStatus.Prepared);
    }

    private static bool PreservesRevisionReceipts(TaskProjectData previous, TaskProjectData next)
    {
        return (previous.RevisionReceipts ?? []).Select(TaskRevisionProof.ReceiptDigest)
            .SequenceEqual((next.RevisionReceipts ?? []).Select(TaskRevisionProof.ReceiptDigest));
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

    private static bool PreservesInputAttempts(IReadOnlyList<PreparationInputAttempt> previous, IReadOnlyList<PreparationInputAttempt> next)
    {
        if (next.Count < previous.Count)
        {
            return false;
        }

        for (var index = 0; index < previous.Count; index++)
        {
            var prior = previous[index];
            var current = next[index];
            if (index == previous.Count - 1 && previous.Count == next.Count && prior.Definitions is null)
            {
                current = current with { Definitions = null, };
            }

            if (InputAttemptDigest(prior) != InputAttemptDigest(current))
            {
                return false;
            }
        }

        return true;
    }

    private static string InputAttemptDigest(PreparationInputAttempt attempt)
    {
        return Digest(JsonSerializer.SerializeToUtf8Bytes(attempt, PlannerJsonContext.Default.PreparationInputAttempt));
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