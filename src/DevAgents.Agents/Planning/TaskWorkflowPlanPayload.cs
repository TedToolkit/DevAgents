// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowPlanPayload.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Agents.Planning;

public sealed record TaskWorkflowPlanPayload(
    string Profile,
    string Rationale,
    IReadOnlyList<string>? TargetFiles,
    IReadOnlyList<TaskWorkflowSlicePlanPayload> Slices,
    bool NeedsAcceptanceTest = false,
    string? BranchName = null,
    string? OwnerQuestion = null);