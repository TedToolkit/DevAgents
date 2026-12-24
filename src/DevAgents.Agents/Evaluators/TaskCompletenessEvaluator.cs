// -----------------------------------------------------------------------
// <copyright file="TaskCompletenessEvaluator.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Evaluators;

public static class TaskCompletenessEvaluator
{
    public static TaskValidationResult EvaluateDeterministic(TaskDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var issues = new List<TaskConfirmationItem>();

        if (string.IsNullOrWhiteSpace(definition.Title))
        {
            issues.Add(new("Task title is empty.", AffectedArea: nameof(definition.Title)));
        }

        if (string.IsNullOrWhiteSpace(definition.Objective))
        {
            issues.Add(new("Task objective is empty.", AffectedArea: nameof(definition.Objective)));
        }

        if (string.IsNullOrWhiteSpace(definition.TargetBranch))
        {
            issues.Add(new("Target branch is not specified.", AffectedArea: nameof(definition.TargetBranch)));
        }

        if (string.IsNullOrWhiteSpace(definition.Deliverable))
        {
            issues.Add(new("Expected deliverable is empty.", AffectedArea: nameof(definition.Deliverable)));
        }

        if (definition.Scope.Count == 0 || definition.Scope.All(string.IsNullOrWhiteSpace))
        {
            issues.Add(new("Task scope has no concrete items.", AffectedArea: nameof(definition.Scope)));
        }

        if (definition.AcceptanceCriteria.Count == 0)
        {
            issues.Add(new("At least one verifiable acceptance criterion is required.",
                AffectedArea: nameof(definition.AcceptanceCriteria)));
        }
        else if (definition.AcceptanceCriteria.Any(c => string.IsNullOrWhiteSpace(c.Outcome) || string.IsNullOrWhiteSpace(c.Proof)))
        {
            issues.Add(new("Every acceptance criterion requires both an observable outcome and a proof obligation.",
                AffectedArea: nameof(definition.AcceptanceCriteria)));
        }

        if (definition.ConfirmationItems is { Count: > 0, } pending)
        {
            issues.AddRange(pending);
        }

        var isComplete = issues.Count == 0;
        var summary = isComplete
            ? "Deterministic completeness checks passed."
            : $"{issues.Count} completeness or confirmation item(s) require attention.";
        return new(isComplete, summary, issues, UsedAiReview: false);
    }

    public static AgentEvalCheck EvaluateForEval(TaskDefinition definition, bool expectConfirmationItems)
    {
        var result = EvaluateDeterministic(definition);
        var hasConfirmations = definition.ConfirmationItems is { Count: > 0, };
        if (expectConfirmationItems)
        {
            var passed = hasConfirmations && !string.IsNullOrWhiteSpace(definition.Title)
                && !string.IsNullOrWhiteSpace(definition.Objective)
                && definition.AcceptanceCriteria.Count > 0;
            return new("CompletenessAndConfirmation", passed, passed ? 1.0 : 0.0,
                passed
                    ? $"Emitted imperfect Task with {definition.ConfirmationItems!.Count} confirmation item(s)."
                    : "Expected an imperfect Task with populated ConfirmationItems and core fields.");
        }

        return new("CompletenessAndConfirmation", result.IsComplete, result.IsComplete ? 1.0 : 0.0, result.Summary);
    }
}