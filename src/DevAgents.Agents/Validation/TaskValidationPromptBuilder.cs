// -----------------------------------------------------------------------
// <copyright file="TaskValidationPromptBuilder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Validation;

public static class TaskValidationPromptBuilder
{
    public static string Build(
        TaskDefinition definition,
        ResolvedOutputLanguage outputLanguage)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(outputLanguage);

        var scopeText = string.Join("\n- ", definition.Scope);
        var constraintsText = string.Join("\n- ", definition.Constraints);
        var criteriaText = string.Join("\n- ",
            definition.AcceptanceCriteria.Select(c => $"[{c.Kind}] {c.Outcome} (Proof: {c.Proof})"));

        return $"""
            You are the Task Completeness Validation agent for target branch `{definition.TargetBranch}`
            (planning revision `{definition.PlanningRevision}`).
            Use read-only repository inspection tools to verify whether this Task Definition is complete,
            consistent, and ready for autonomous TDD execution.

            Output language requirement:
            - Write `summary` and every item in `issues` (`question`, `defaultAssumption`, `alternative`, `affectedArea`)
              in {outputLanguage.InstructionName} (`{outputLanguage.CultureTag}`).

            Validate the requested outcome, not an implementation plan. Pass when the outcome is clear and verifiable.
            Planning owns file choices, architecture, test design, investigation and other reversible decisions.
            Scope, constraints and a separate deliverable can be absent for Issue-derived Tasks. A requested change can
            intentionally supersede existing behavior or documentation. Optional native checks are not mandatory evidence.
            Never assume permission. Ask about authorization only if the requested outcome itself requires it.
            Treat explicit Owner answers in Context as clarifications to the corresponding questions, newest answer first.
            Do not ask an answered question again, introduce unrelated requirements, or waive repository policy.
            Return `isComplete: true` with empty `issues` unless a missing owner decision, contradiction or unverifiable
            acceptance outcome actually prevents safe execution. Otherwise return false and only the blocking decisions.
            - Set `affectedArea` to Title, Objective, Context, TargetBranch, Scope, Constraints, Deliverable or AcceptanceCriteria.
            - Ask one concise question per decision. Supply two direct answers the owner can select, not instructions:
              `defaultAssumption` (safe recommended answer) and `alternative` (a distinct viable answer).
            - Do NOT modify any repository or Task files; this is a read-only review.

            Task Definition (Revision {definition.Revision}):
            Title: {definition.Title}
            Kind: {definition.Kind}
            Objective: {definition.Objective}
            Context: {definition.Context}
            Deliverable: {definition.Deliverable}
            Scope:
            - {scopeText}
            Constraints:
            - {constraintsText}
            Acceptance Criteria:
            - {criteriaText}
            """;
    }
}