// -----------------------------------------------------------------------
// <copyright file="TaskDefinitionEdit.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>The owner's editable Task content, retaining its source and dependency identities.</summary>
/// <param name="Title"></param>
/// <param name="Objective"></param>
/// <param name="Context"></param>
/// <param name="Scope"></param>
/// <param name="Constraints"></param>
/// <param name="AcceptanceCriteria"></param>
/// <param name="Deliverable"></param>
/// <param name="DeliveryMode"></param>
/// <param name="ClearConfirmationItems"></param>
/// <param name="TargetBranch"></param>
/// <param name="Kind"></param>
/// <param name="ConfirmationItems"></param>
/// <param name="UpdateConfirmationItems"></param>
/// <param name="LinkedIssues"></param>
/// <param name="UpdateLinkedIssues"></param>
/// <param name="Prerequisites"></param>
/// <param name="UpdatePrerequisites"></param>
/// <param name="WorktreeBranch"></param>
/// <param name="UpdateWorktreeBranch"></param>
public sealed record TaskDefinitionEdit(string Title, string Objective, string Context, IReadOnlyList<string> Scope,
    IReadOnlyList<string> Constraints, IReadOnlyList<TaskCriterion> AcceptanceCriteria, string Deliverable,
    TaskDeliveryMode? DeliveryMode = null, bool ClearConfirmationItems = false,
    string? TargetBranch = null, string? Kind = null,
    IReadOnlyList<TaskConfirmationItem>? ConfirmationItems = null, bool UpdateConfirmationItems = false,
    IReadOnlyList<TaskIssueSelection>? LinkedIssues = null, bool UpdateLinkedIssues = false,
    IReadOnlyList<TaskPrerequisite>? Prerequisites = null, bool UpdatePrerequisites = false,
    string? WorktreeBranch = null, bool UpdateWorktreeBranch = false);