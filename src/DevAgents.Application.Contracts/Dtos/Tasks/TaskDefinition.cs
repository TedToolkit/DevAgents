// -----------------------------------------------------------------------
// <copyright file="TaskDefinition.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record TaskDefinition(int Revision, string Kind, string Title, string Objective, string Context,
    IReadOnlyList<string> Scope, IReadOnlyList<string> Constraints, IReadOnlyList<TaskCriterion> AcceptanceCriteria,
    string TargetBranch, string PlanningRevision, IReadOnlyList<TaskSource> Sources,
    IReadOnlyList<TaskPrerequisite> Prerequisites, string Deliverable,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskDeliveryMode? DeliveryMode = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<TaskConfirmationItem>? ConfirmationItems = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsManual = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? WorktreeBranch = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? RequireDeliveryApproval = null);