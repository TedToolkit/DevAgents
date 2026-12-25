// -----------------------------------------------------------------------
// <copyright file="PlannerJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true, UseStringEnumConverter = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(PlannerProposal))]
[JsonSerializable(typeof(BatchPlannerProposal))]
[JsonSerializable(typeof(BatchPlannerInput))]
[JsonSerializable(typeof(PlannerInput))]
[JsonSerializable(typeof(TaskProjectData))]
[JsonSerializable(typeof(TaskDefinition))]
[JsonSerializable(typeof(TaskWorkflowRevision))]
[JsonSerializable(typeof(PreparationReceipt))]
[JsonSerializable(typeof(PreparationAttempt))]
[JsonSerializable(typeof(PreparationInputAttempt))]
[JsonSerializable(typeof(RequirementInventory))]
[JsonSerializable(typeof(ObservedIssue))]
[JsonSerializable(typeof(TaskRevisionDraft))]
[JsonSerializable(typeof(TaskRevisionReceipt))]
[JsonSerializable(typeof(PreparationClarification))]
[JsonSerializable(typeof(TaskFieldSuggestionPayload))]
[JsonSerializable(typeof(TaskFieldSuggestionOptionPayload))]
[JsonSerializable(typeof(TaskFieldSuggestionOption))]
internal sealed partial class PlannerJsonContext : JsonSerializerContext;