// -----------------------------------------------------------------------
// <copyright file="ParsedBranchAuditPlan.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Chat;

public sealed record ParsedBranchAuditPlan(
    bool MaterializeRequested,
    BranchAuditPlan Plan,
    IReadOnlyList<string> SelectedKeys,
    string? FollowUpQuestion,
    IReadOnlyList<ChatQuestion>? ClarifyingQuestions = null);