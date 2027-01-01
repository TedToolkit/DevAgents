// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowSlicePlanPayload.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Agents.Planning;

public sealed record TaskWorkflowSlicePlanPayload(
    string Title,
    string Objective,
    IReadOnlyList<string> CriterionIds,
    IReadOnlyList<string>? TargetFiles = null,
    string? Profile = null);