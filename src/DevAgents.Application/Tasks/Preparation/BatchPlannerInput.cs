// -----------------------------------------------------------------------
// <copyright file="BatchPlannerInput.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;

namespace DevAgents.Application.Tasks;

internal sealed record BatchPlannerInput(PlannerInput Planning, IReadOnlyList<BatchDefinitionRequest> PendingDefinitions,
    IReadOnlyList<TaskIssueSelection> PlanningSources);