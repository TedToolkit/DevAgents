// -----------------------------------------------------------------------
// <copyright file="TaskDefinitionEdit.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>The owner's editable Task content, retaining its source and dependency identities.</summary>
public sealed record TaskDefinitionEdit(string Title, string Objective, string Context, IReadOnlyList<string> Scope,
    IReadOnlyList<string> Constraints, IReadOnlyList<TaskCriterion> AcceptanceCriteria, string Deliverable,
    TaskDeliveryMode? DeliveryMode = null, bool ClearConfirmationItems = false,
    string? TargetBranch = null, string? Kind = null,
    IReadOnlyList<TaskConfirmationItem>? ConfirmationItems = null, bool UpdateConfirmationItems = false,
    IReadOnlyList<TaskIssueSelection>? LinkedIssues = null, bool UpdateLinkedIssues = false,
    IReadOnlyList<TaskPrerequisite>? Prerequisites = null, bool UpdatePrerequisites = false,
    string? WorktreeBranch = null, bool UpdateWorktreeBranch = false,
    bool? RequireDeliveryApproval = null, bool UpdateDeliveryApproval = false,
    IReadOnlyList<string>? ConfirmationAnswers = null);