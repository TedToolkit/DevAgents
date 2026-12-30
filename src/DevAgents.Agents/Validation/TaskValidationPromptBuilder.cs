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
            - Write `summary` and every item in `issues` (`question`, `defaultAssumption`, `affectedArea`)
              in {outputLanguage.InstructionName} (`{outputLanguage.CultureTag}`).

            Judge the requested outcome. Planning owns implementation details, files and test procedures.
            Scope, constraints and a separate deliverable can be absent for Issue-derived Tasks.
            1. Consistency between objective, acceptance criteria and any explicit constraints.
            2. Verifiable Acceptance Criteria (concrete, testable Outcome and Proof obligation).
            3. Grounding in `{definition.TargetBranch}` (referenced files/behaviors exist or are clearly new).
            4. Missing decisions or ambiguities that would force an implementing agent to guess.

            If the Task is complete and ready for execution, return `isComplete: true` with an empty `issues` list.
            If any issue, ambiguity, or missing detail is found, return `isComplete: false` and list each concrete item in `issues`:
            - Set `affectedArea` to one of: `Title`, `Objective`, `Context`, `TargetBranch`, `Scope`, `Constraints`, `Deliverable`, `AcceptanceCriteria`.
            - Write a clear question or problem description in `question`, and concrete fix guidance in `defaultAssumption`.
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