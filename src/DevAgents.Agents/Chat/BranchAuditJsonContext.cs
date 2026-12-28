// -----------------------------------------------------------------------
// <copyright file="BranchAuditJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Chat;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(BranchAuditPlanResponse))]
[JsonSerializable(typeof(BranchAuditCandidateResponse))]
[JsonSerializable(typeof(BranchAuditDraftsResponse))]
[JsonSerializable(typeof(BranchAuditDraftItemResponse))]
[JsonSerializable(typeof(BranchAuditPlan))]
[JsonSerializable(typeof(BranchAuditCandidate[]))]
internal sealed partial class BranchAuditJsonContext : JsonSerializerContext;