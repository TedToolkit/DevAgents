// -----------------------------------------------------------------------
// <copyright file="PlannerProposal.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

internal sealed record PlannerProposal(IReadOnlyList<PlannerProposal.Inventory> Inventories, IReadOnlyList<PlannerProposal.Delivery> Tasks,
    IReadOnlyList<PlannerProposal.Reuse> ReuseTasks, IReadOnlyList<PlannerProposal.Unresolved> UnresolvedRequirements, string Rationale)
{
    internal sealed record Inventory(long IssueId, string Revision, IReadOnlyList<SourceRequirement> Requirements);

    internal sealed record Delivery(string Key, string Kind, string Title, string Objective, string Context,
        IReadOnlyList<string> Scope, IReadOnlyList<string> Constraints, IReadOnlyList<Criterion> AcceptanceCriteria,
        string TargetBranch, IReadOnlyList<Allocation> Coverage, IReadOnlyList<Dependency> Prerequisites, string Deliverable,
        IReadOnlyList<TaskConfirmationItem>? ConfirmationItems = null);

    internal sealed record Criterion(string Key, string Outcome, string Proof,
        [property: JsonRequired] TaskCriterionKind Kind = TaskCriterionKind.Outcome);

    internal sealed record Allocation(long IssueId, string Revision, string RequirementKey, IReadOnlyList<string> CriterionKeys);

    internal sealed record Reuse(int TaskId, int DefinitionRevision, IReadOnlyList<Allocation> Coverage);

    internal sealed record Dependency(string? ProposedTaskKey, int? ExistingTaskId, string? ExternalIssue, string RequiredOutcome,
        string? TargetBranch = null, long? UnresolvedIssueId = null, string? UnresolvedRevision = null,
        string? UnresolvedRequirementKey = null);

    internal sealed record Unresolved(long IssueId, string Revision, string RequirementKey, string Question);
}