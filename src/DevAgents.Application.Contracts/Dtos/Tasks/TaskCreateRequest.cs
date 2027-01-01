// -----------------------------------------------------------------------
// <copyright file="TaskCreateRequest.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record TaskCreateRequest(
    string Title,
    string Kind,
    string Objective,
    string Context,
    IReadOnlyList<string> Scope,
    IReadOnlyList<string> Constraints,
    IReadOnlyList<TaskCriterion> AcceptanceCriteria,
    string TargetBranch,
    string Deliverable,
    TaskDeliveryMode? DeliveryMode = null,
    IReadOnlyList<TaskIssueSelection>? LinkedIssues = null,
    string? WorktreeBranch = null);