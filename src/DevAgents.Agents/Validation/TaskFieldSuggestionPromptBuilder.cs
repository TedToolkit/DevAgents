// -----------------------------------------------------------------------
// <copyright file="TaskFieldSuggestionPromptBuilder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Validation;

public static class TaskFieldSuggestionPromptBuilder
{
    public static string Build(
        TaskDefinition definition,
        string affectedArea,
        IReadOnlyList<TaskConfirmationItem> fieldIssues,
        ResolvedOutputLanguage outputLanguage)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentException.ThrowIfNullOrWhiteSpace(affectedArea);
        ArgumentNullException.ThrowIfNull(fieldIssues);
        ArgumentNullException.ThrowIfNull(outputLanguage);

        var scopeText = string.Join("\n- ", definition.Scope);
        var constraintsText = string.Join("\n- ", definition.Constraints);
        var criteriaText = string.Join("\n- ",
            definition.AcceptanceCriteria.Select(c => $"[{c.Kind}] {c.Id}: {c.Outcome} (Proof: {c.Proof})"));
        var issuesText = fieldIssues.Count == 0
            ? "(User requested general improvement for this field)"
            : string.Join("\n- ", fieldIssues.Select(item =>
                string.IsNullOrWhiteSpace(item.DefaultAssumption)
                    ? item.Question
                    : $"{item.Question} (Guidance: {item.DefaultAssumption})"));

        var fieldKindHint = affectedArea switch
        {
            "Scope" or "Constraints"
                => "Populate `suggestedList` (array of strings) and leave `suggestedText` and `suggestedCriteria` null.",
            "AcceptanceCriteria"
                => "Populate `suggestedCriteria` (array of `{ id, outcome, proof, kind }`) "
                    + "and leave `suggestedText` and `suggestedList` null.",
            _ => "Populate `suggestedText` (single string) and leave `suggestedList` and `suggestedCriteria` null.",
        };

        return $"""
            You are a read-only Task authoring assistant for target branch `{definition.TargetBranch}`.
            The human owner asked for a suggested fix ONLY for the `{affectedArea}` field of this Task.
            Do NOT modify any files. The human owner will review your suggestion before deciding whether to apply it.

            Output language requirement:
            - Write `explanation`, `label`, `rationale`, and the suggested field content in {outputLanguage.InstructionName}
              (`{outputLanguage.CultureTag}`).

            Response shape requirement:
            - Return 2 to 3 distinct candidate options in `options` so the maintainer can choose the best fit.
            - Each option must provide a short `label` (2-5 words), a concise `rationale`, and the candidate value:
            - {fieldKindHint}

            Reported issues for `{affectedArea}`:
            - {issuesText}

            Current Task Definition (Revision {definition.Revision}):
            Title: {definition.Title}
            Kind: {definition.Kind}
            TargetBranch: {definition.TargetBranch}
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