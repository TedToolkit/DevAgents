// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowPlanPayload.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Agents.Planning;

public sealed record TaskWorkflowPlanPayload(
    string Profile,
    string Rationale,
    IReadOnlyList<string>? TargetFiles,
    IReadOnlyList<TaskWorkflowSlicePlanPayload> Slices,
    bool NeedsAcceptanceTest = false,
    string? BranchName = null);