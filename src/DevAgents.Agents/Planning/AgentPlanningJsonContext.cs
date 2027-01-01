// -----------------------------------------------------------------------
// <copyright file="AgentPlanningJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevAgents.Agents.Planning;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(TaskWorkflowPlanPayload))]
[JsonSerializable(typeof(TaskWorkflowSlicePlanPayload))]
[JsonSerializable(typeof(IntegrationConflictResolutionPayload))]
public sealed partial class AgentPlanningJsonContext : JsonSerializerContext;