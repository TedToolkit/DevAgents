// -----------------------------------------------------------------------
// <copyright file="PlannerInput.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Tasks;

internal sealed record PlannerInput(RepositoryIdentity Project, IReadOnlyList<ObservedIssue> SelectedIssues,
    IReadOnlyList<RequirementInventory> ExistingInventories, IReadOnlyList<PlannerExistingTask> ExistingTasks,
    IReadOnlyList<TaskBranchContext> Targets, string DefaultTarget, IReadOnlyList<string> UnavailableTargets,
    IReadOnlyList<PreparationClarification>? Clarifications = null,
    IReadOnlyList<IssueDefinition>? IssueDefinitions = null);