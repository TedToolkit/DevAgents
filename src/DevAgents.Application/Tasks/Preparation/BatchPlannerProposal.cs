// -----------------------------------------------------------------------
// <copyright file="BatchPlannerProposal.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;

namespace DevAgents.Application.Tasks;

internal sealed record BatchPlannerProposal(IReadOnlyList<BatchDefinitionDraft> Definitions,
    IReadOnlyList<BatchPlannerProposal.Brief> Tasks, IReadOnlyList<PlannerProposal.Unresolved> UnresolvedRequirements, string Rationale)
{
    internal sealed record Brief(string Key, string Kind, string Title, string Objective, IReadOnlyList<Requirement> Requirements,
        IReadOnlyList<PlannerProposal.Dependency> Prerequisites, IReadOnlyList<TaskConfirmationItem>? ConfirmationItems = null);

    internal sealed record Requirement(long IssueId, string RequirementKey);
}