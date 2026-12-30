// -----------------------------------------------------------------------
// <copyright file="TaskPreparationService.Batch.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Schema;

using DevAgents.Agents;
using DevAgents.Agents.Prepare;
using DevAgents.Application.Agents;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;

namespace DevAgents.Application.Tasks;

public sealed partial class TaskPreparationService
{
    private async Task<BatchPlannerExecution> RunBatchPlannerAsync(TaskWorkspaceContext context, TaskProjectData data,
        TaskPreparation preparation, IReadOnlyList<BatchDefinitionRequest> pending, IReadOnlyList<IssueDefinition> current,
        CancellationToken cancellationToken)
    {
        var (_, blocked) = DefinitionQuestions(data, current.Select(item => item.Source).ToArray(), current);
        var eligible = pending.Select(item => item.Source.Reference).Concat(current.Select(item => item.Source))
            .Where(source => !blocked.Contains(source.IssueId)).ToArray();
        var inventories = data.Inventories.ToDictionary(item => item.Source);
        foreach (var definition in current)
        {
            inventories[definition.Source] = definition.Inventory;
        }

        var planning = new PlannerInput(context.Registration.Identity,
            context.Sources.Where(source => pending.All(item => item.Source.Reference != source.Reference)).ToArray(),
            inventories.Values.Where(item => eligible.Contains(item.Source)).ToArray(),
            data.Tasks.Where(task => !task.IsArchived && !task.Current.Sources.Any(source =>
                    eligible.Any(item => item.IssueId == source.Source.IssueId && item != source.Source)))
                .Select(task => new PlannerExistingTask(task.Id, task.Current, ExistingTaskStatus(task))).ToArray(),
            [context.Target,], context.Target.Branch, [], preparation.Clarifications, current);
        var input = new BatchPlannerInput(planning, pending, eligible);
        var outputLanguage = ResolveProjectOutputLanguage(context.Registration.Identity);
        var prompt = PreparePromptBuilder.BuildBatchPrompt(
            context.Target.Branch,
            outputLanguage,
            preparation.Granularity,
            JsonSerializer.Serialize(input, PlannerJsonContext.Default.BatchPlannerInput));
        var schema = StrictJsonSchemaBuilder.Build(PlannerJsonContext.Default.BatchPlannerProposal);
        var scope = new ChatContext(context.WorkspaceId, context.Registration.Identity, PreparationId: preparation.Id);
        await workspace.CheckChatTextAsync(scope, prompt, cancellationToken).ConfigureAwait(false);
        var started = time.GetUtcNow();
        var checkout = await workspace.OpenPlanningCheckoutAsync(context, cancellationToken).ConfigureAwait(false);
        await using var lifetime = checkout.ConfigureAwait(false);
        var roleAssignment = workspace.ResolveEffectiveAgentAssignment(context.Registration.Identity, AgentRole.Prepare);
        var result = await agents.AnalyzeAsync(checkout.Directory, prompt, null, schema, null,
            cancellationToken, usesInteractiveSlot: false, roleAssignment: roleAssignment).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(result.FinalResponse))
        {
            await workspace.CheckChatTextAsync(scope, result.FinalResponse, cancellationToken).ConfigureAwait(false);
        }

        var response = RequireStructuredResponse(result);
        var proposal = JsonSerializer.Deserialize(response, PlannerJsonContext.Default.BatchPlannerProposal)
            ?? throw new InvalidDataException("The Prepare agent returned no structured batch proposal.");
        if (proposal.Definitions is null || proposal.Tasks is null || proposal.UnresolvedRequirements is null
            || proposal.Definitions.Any(item => item?.Definition is null || item.Source is null)
            || proposal.Tasks.Any(item => item?.Requirements is null || item.Prerequisites is null))
        {
            throw new InvalidDataException("Invalid Prepare response. Expected definitions, Tasks with requirements and prerequisites,"
                + " and unresolved requirements. Use empty arrays for optional lists.");
        }

        return new(started, result, proposal);
    }

    private static async Task<TaskProjectData> AdmitBatchPlanAsync(ITaskUnitOfWork claim, TaskPreparation preparation,
        Dictionary<string, TaskBranchContext> targets, IReadOnlyList<IssueDefinition> definitions, BatchPlannerExecution execution,
        CancellationToken cancellationToken)
    {
        var result = execution.Result;
        var attempt = new PreparationAttempt(execution.StartedAt, result.Runtime, result.ModelId, result.SessionId, result.RunId,
            null, result.ReasoningEffort, result.ToolCalls,
            targets.Values.Select(target => new PreparationTarget(target.Branch, target.Revision)).ToArray(),
            Clarifications: preparation.Clarifications?.Select(item =>
                new PreparationClarificationReference(item.MessageId, TaskRevisionProof.ClarificationDigest(item))).ToArray(),
            IssueDefinitions: definitions.Select(IssueDefinitionPlanning.Reference).ToArray(), BatchProposal: result.FinalResponse);
        await PersistAttemptAsync(claim, preparation with { Attempts = [.. preparation.Attempts, attempt,], }, cancellationToken)
            .ConfigureAwait(false);
        var proposal = NormalizeBatchPlan(execution.Proposal, definitions, preparation.EffectiveTarget);
        var accepted = attempt with
        {
            StructuredProposal = JsonSerializer.Serialize(proposal, PlannerJsonContext.Default.PlannerProposal),
        };
        preparation = preparation with { Attempts = [.. preparation.Attempts, accepted,], };
        await PersistAttemptAsync(claim, preparation, cancellationToken).ConfigureAwait(false);
        return TaskAdmission.Apply(claim.Data, preparation, proposal, Revisions(targets), definitions);
    }

    private static PlannerProposal NormalizeBatchPlan(BatchPlannerProposal batch, IReadOnlyList<IssueDefinition> definitions, string target)
    {
        var keys = new Dictionary<(long IssueId, string Revision, string Key), string>();
        foreach (var definition in definitions)
        {
            var draft = batch.Definitions.SingleOrDefault(item => item.Source == definition.Source);
            var proposedRequirements = draft?.Definition.Requirements ?? definition.Requirements;
            if (proposedRequirements.Count != definition.Requirements.Count)
            {
                throw new InvalidDataException("The Prepare agent changed a validated requirement inventory.");
            }

            foreach (var pair in proposedRequirements.Zip(definition.Requirements))
            {
                keys.Add((definition.Source.IssueId, definition.Source.Revision, pair.First.Id), pair.Second.Id);
            }
        }

        string Map(long issueId, string revision, string key)
        {
            return keys.TryGetValue((issueId, revision, key), out var stable) ? stable
                : throw new InvalidDataException("The Prepare agent referenced a requirement outside the selected planning scope.");
        }

        PlannerProposal.Dependency MapDependency(PlannerProposal.Dependency dependency)
        {
            return dependency.UnresolvedIssueId is { } id && dependency.UnresolvedRevision is { } revision
                && dependency.UnresolvedRequirementKey is { } key
                ? dependency with { UnresolvedRequirementKey = Map(id, revision, key), } : dependency;
        }

        if (batch.Tasks.Any(task => task?.Requirements is not { Count: > 0, }
                || task.Requirements.Any(item => item is null) || task.Prerequisites.Any(item => item is null))
            || batch.UnresolvedRequirements.Any(item => item is null))
        {
            throw new InvalidDataException("Each Task must identify the Issue requirements it delivers.");
        }

        var byId = definitions.ToDictionary(item => item.Source.IssueId);
        PlannerProposal.Delivery Expand(BatchPlannerProposal.Brief brief)
        {
            var criteria = new List<PlannerProposal.Criterion>();
            var coverage = new List<PlannerProposal.Allocation>();
            var constraints = new List<string>();
            var context = new List<string>();
            foreach (var reference in brief.Requirements)
            {
                if (!byId.TryGetValue(reference.IssueId, out var source))
                {
                    throw new InvalidDataException("The Task references an Issue outside the selection.");
                }

                var id = Map(reference.IssueId, source.Source.Revision, reference.RequirementKey);
                var mapped = new HashSet<string>(StringComparer.Ordinal);
                foreach (var criterion in source.AcceptanceCriteria.Where(item => item.RequirementId == id))
                {
                    var outcome = TaskAdmission.Normalize(criterion.Outcome);
                    var index = criteria.FindIndex(item => TaskAdmission.Normalize(item.Outcome) == outcome);
                    if (index < 0)
                    {
                        var key = FormattableString.Invariant($"ac-{criteria.Count + 1}");
                        criteria.Add(new(key, criterion.Outcome, criterion.Proof, criterion.Kind));
                        mapped.Add(key);
                        continue;
                    }

                    var existing = criteria[index];
                    if (existing.Kind != criterion.Kind)
                    {
                        throw new InvalidDataException($"Conflicting acceptance kinds for '{criterion.Outcome}'. Prepare separately.");
                    }

                    mapped.Add(existing.Key);
                    if (existing.Proof != criterion.Proof)
                    {
                        criteria[index] = existing with { Proof = existing.Proof + Environment.NewLine + criterion.Proof, };
                    }
                }

                coverage.Add(new(reference.IssueId, source.Source.Revision, id, mapped.ToArray()));
                constraints.AddRange(source.Constraints);
                context.Add(source.Title);
            }

            return new(brief.Key, brief.Kind, brief.Title, brief.Objective, string.Join(Environment.NewLine, context.Distinct()),
                [], constraints.DistinctBy(TaskAdmission.Normalize).ToArray(), criteria, target, coverage,
                brief.Prerequisites.Select(MapDependency).ToArray(), "",
                brief.ConfirmationItems);
        }

        var inventories = definitions.Select(item =>
            new PlannerProposal.Inventory(item.Source.IssueId, item.Source.Revision, item.Requirements)).ToArray();
        return new(inventories, batch.Tasks.Select(Expand).ToArray(), [],
            batch.UnresolvedRequirements.Select(item => item with
            {
                RequirementKey = Map(item.IssueId, item.Revision, item.RequirementKey),
            }).ToArray(), batch.Rationale);
    }

    private sealed record BatchPlannerExecution(DateTimeOffset StartedAt, AgentRunResult Result, BatchPlannerProposal Proposal);
}