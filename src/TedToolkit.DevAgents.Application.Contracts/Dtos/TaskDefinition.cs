// -----------------------------------------------------------------------
// <copyright file="TaskDefinition.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record TaskDefinition(int Revision, string Kind, string Title, string Objective, string Context,
    IReadOnlyList<string> Scope, IReadOnlyList<string> Constraints, IReadOnlyList<TaskCriterion> AcceptanceCriteria,
    string TargetBranch, string PlanningRevision, IReadOnlyList<TaskSource> Sources,
    IReadOnlyList<TaskPrerequisite> Prerequisites, string Deliverable);