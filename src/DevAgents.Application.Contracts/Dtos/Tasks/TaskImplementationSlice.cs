// -----------------------------------------------------------------------
// <copyright file="TaskImplementationSlice.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record TaskImplementationSlice(int Id, string Title, string Objective, IReadOnlyList<string> CriterionIds,
    IReadOnlyList<TaskWorkflowStage> Stages,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskWorkflowProfile? Profile = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? TargetFiles = null);