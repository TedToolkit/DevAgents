// -----------------------------------------------------------------------
// <copyright file="BatchPlannerInput.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;

namespace DevAgents.Application.Tasks;

internal sealed record BatchPlannerInput(PlannerInput Planning, IReadOnlyList<BatchDefinitionRequest> PendingDefinitions,
    IReadOnlyList<TaskIssueSelection> PlanningSources);