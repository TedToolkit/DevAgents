// -----------------------------------------------------------------------
// <copyright file="TaskReviewPromptBuilder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Review;

public static class TaskReviewPromptBuilder
{
    public static string Build(
        TaskDefinition definition,
        string candidateSha,
        string verificationSummary,
        string diffStat,
        string diffContent,
        string contextMap,
        ResolvedOutputLanguage outputLanguage)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentException.ThrowIfNullOrWhiteSpace(candidateSha);
        ArgumentException.ThrowIfNullOrWhiteSpace(verificationSummary);
        ArgumentException.ThrowIfNullOrWhiteSpace(contextMap);
        ArgumentNullException.ThrowIfNull(outputLanguage);

        var sb = new StringBuilder();
        sb.AppendLine("You are the independent Reviewer agent for DevAgents.")
            .AppendLine("This is a READ-ONLY review stage. Do NOT modify files or run writes.")
            .AppendLine("The complete candidate diff is provided below. Ground your review primarily in the Task contract,")
            .AppendLine("verification proof, and candidate diff; avoid broad codebase exploration unless checking a factual claim.")
            .AppendLine("Return ONLY valid JSON matching the requested schema.")
            .AppendLine()
            .AppendLine("Verdict rules:")
            .AppendLine("- `Approved`: all acceptance criteria and principles are satisfied with no blocking issues.")
            .AppendLine("- `SliceRework`: localized defects inside existing slice(s) that can be fixed in-place.")
            .AppendLine("- `Replan`: structural/architectural flaws or wrong slice boundaries requiring a fresh Plan.")
            .AppendLine("- `Escalate`: out-of-scope requirement changes or owner policy decisions needed.")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture,
                $"Write `summary` and finding descriptions in {outputLanguage.InstructionName} (`{outputLanguage.CultureTag}`).")
            .AppendLine()
            .AppendLine(contextMap.Trim())
            .AppendLine()
            .AppendLine("## Task Contract")
            .AppendLine(CultureInfo.InvariantCulture, $"- Title: {definition.Title}")
            .AppendLine(CultureInfo.InvariantCulture, $"- Objective: {definition.Objective}")
            .AppendLine(CultureInfo.InvariantCulture, $"- Candidate SHA: `{candidateSha}`")
            .AppendLine(CultureInfo.InvariantCulture, $"- Harness Verification: {verificationSummary}")
            .AppendLine("- Acceptance Criteria:");

        foreach (var item in definition.AcceptanceCriteria)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"  - `{item.Id}` [{item.Kind}]: {item.Outcome}");
        }

        if (!string.IsNullOrWhiteSpace(diffStat))
        {
            sb.AppendLine()
                .AppendLine("## Candidate Diff Stat")
                .AppendLine("```text")
                .AppendLine(diffStat.Trim())
                .AppendLine("```");
        }

        if (!string.IsNullOrWhiteSpace(diffContent))
        {
            sb.AppendLine()
                .AppendLine("## Candidate Diff")
                .AppendLine("```diff")
                .AppendLine(diffContent.Trim())
                .AppendLine("```");
        }

        return sb.ToString().TrimEnd();
    }
}