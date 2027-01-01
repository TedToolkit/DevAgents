// -----------------------------------------------------------------------
// <copyright file="TaskFieldCorrections.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Known field diagnostics, including those already persisted in older Task revisions.</summary>
public static class TaskFieldCorrections
{
    public const string EMPTY_TITLE = "Task title is empty.";

    public const string EMPTY_OBJECTIVE = "Task objective is empty.";

    public const string EMPTY_CONTEXT = "Task context is empty.";

    public const string MISSING_BRANCH = "Target branch is not specified.";

    public const string EMPTY_DELIVERABLE = "Expected deliverable is empty.";

    public const string EMPTY_SCOPE = "Task scope has no concrete items.";

    public const string MISSING_CRITERIA = "At least one verifiable acceptance criterion is required.";

    public const string INCOMPLETE_CRITERION = "Every acceptance criterion requires both an observable outcome and a proof obligation.";

    public static bool IsMissingContent(TaskConfirmationItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Question is EMPTY_TITLE or EMPTY_OBJECTIVE or EMPTY_CONTEXT or MISSING_BRANCH or EMPTY_DELIVERABLE
            or EMPTY_SCOPE or MISSING_CRITERIA or INCOMPLETE_CRITERION;
    }

    public static bool IsOwnerDecision(TaskConfirmationItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return !IsMissingContent(item) && !(item.AffectedArea == nameof(TaskDefinition.Prerequisites)
            && (item.Question.StartsWith("Prerequisite &", StringComparison.Ordinal)
                || item.Question.StartsWith("Cancelled prerequisite &", StringComparison.Ordinal)));
    }
}