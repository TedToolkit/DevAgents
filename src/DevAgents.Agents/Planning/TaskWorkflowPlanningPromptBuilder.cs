// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowPlanningPromptBuilder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Planning;

public static class TaskWorkflowPlanningPromptBuilder
{
    public static string Build(
        TaskDefinition definition,
        string contextMap,
        ResolvedOutputLanguage outputLanguage,
        TaskWorkflowProfile defaultProfile,
        string? priorReviewFindings = null,
        string? diffStat = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition.Title);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition.Objective);
        ArgumentException.ThrowIfNullOrWhiteSpace(contextMap);
        ArgumentNullException.ThrowIfNull(outputLanguage);

        var sb = new StringBuilder();
        sb.AppendLine("You are the Planner agent for DevAgents Task Workflow execution.")
            .AppendLine("This is a READ-ONLY planning stage. Do not modify repository files or run tests.")
            .AppendLine("Return ONLY valid JSON matching the requested schema.")
            .AppendLine()
            .AppendLine("Output language requirement (MANDATORY):")
            .AppendLine(CultureInfo.InvariantCulture,
                $"- Write human-readable fields (`rationale`, slice `title`, slice `objective`) in {outputLanguage.InstructionName} (culture `{outputLanguage.CultureTag}`).")
            .AppendLine("- Keep `profile` (`CodeTdd`, `Documentation`, `Investigation`), `criterionIds`, and `targetFiles` paths exact.")
            .AppendLine()
            .AppendLine("Derive the implementation approach, file scope and verification steps from the objective and criteria.")
            .AppendLine("Preserve explicit product constraints. Do not expand the requested outcome.")
            .AppendLine("Decide reversible implementation details yourself. Set ownerQuestion to null when ready.")
            .AppendLine("If a missing product decision or authorization blocks safe progress, return the same JSON shape")
            .AppendLine("with one concise ownerQuestion in the output language, a safe suggestion, and empty slices.")
            .AppendLine("Use prior owner guidance to resolve that decision. Never ask the owner to fix your output format.")
            .AppendLine("Planning & token-efficiency rules:")
            .AppendLine("- Select the minimal Workflow Profile: `Documentation` for doc/spec changes without runtime behavior;")
            .AppendLine("  `Investigation` for read-only analysis; `CodeTdd` for behavioral code changes.")
            .AppendLine("- Fold small single-file or single-topic tasks into 1 cohesive slice.")
            .AppendLine("- Map every slice's `criterionIds` strictly to existing acceptance criterion IDs listed below.")
            .AppendLine("- List only the exact `targetFiles` needed by each slice so downstream execution stays focused.")
            .AppendLine()
            .AppendLine(contextMap.Trim())
            .AppendLine()
            .AppendLine("## Task Definition")
            .AppendLine(CultureInfo.InvariantCulture, $"- Kind: {definition.Kind}")
            .AppendLine(CultureInfo.InvariantCulture, $"- Default Inferred Profile: {defaultProfile}")
            .AppendLine(CultureInfo.InvariantCulture, $"- Title: {definition.Title}")
            .AppendLine(CultureInfo.InvariantCulture, $"- Objective: {definition.Objective}");

        if (!string.IsNullOrWhiteSpace(definition.Context))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Context: {definition.Context}");
        }

        if (definition.Scope.Count > 0)
        {
            sb.AppendLine("- Scope:");
            foreach (var item in definition.Scope)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - {item}");
            }
        }

        if (definition.Constraints.Count > 0)
        {
            sb.AppendLine("- Constraints:");
            foreach (var item in definition.Constraints)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - {item}");
            }
        }

        sb.AppendLine("- Acceptance Criteria:");
        foreach (var criterion in definition.AcceptanceCriteria)
        {
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"  - `{criterion.Id}` [{criterion.Kind}]: {criterion.Outcome} (Proof: {criterion.Proof})");
        }

        if (!string.IsNullOrWhiteSpace(definition.Deliverable))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Deliverable: {definition.Deliverable}");
        }

        if (!string.IsNullOrWhiteSpace(priorReviewFindings) || !string.IsNullOrWhiteSpace(diffStat))
        {
            sb.AppendLine()
                .AppendLine("## Re-Plan Context (Preserve Valid Prior Progress)");
            if (!string.IsNullOrWhiteSpace(diffStat))
            {
                sb.AppendLine("Current candidate diff stat:")
                    .AppendLine(diffStat.Trim());
            }

            if (!string.IsNullOrWhiteSpace(priorReviewFindings))
            {
                sb.AppendLine("Blocking findings from prior Review:")
                    .AppendLine(priorReviewFindings.Trim());
            }
        }

        return sb.ToString().TrimEnd();
    }
}