// -----------------------------------------------------------------------
// <copyright file="TaskImplementationSlice.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record TaskImplementationSlice(int Id, string Title, string Objective, IReadOnlyList<string> CriterionIds,
    IReadOnlyList<TaskWorkflowStage> Stages,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskWorkflowProfile? Profile = null);