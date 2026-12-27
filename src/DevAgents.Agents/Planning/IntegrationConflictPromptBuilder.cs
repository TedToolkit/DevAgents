// -----------------------------------------------------------------------
// <copyright file="IntegrationConflictPromptBuilder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Planning;

public static class IntegrationConflictPromptBuilder
{
    public static string BuildDeveloper(
        TaskDefinition definition,
        string targetBranch,
        string targetCommitSha,
        IReadOnlyList<string> conflictingFiles,
        string? failureDigest,
        string? upstreamSummary,
        string? upstreamDiff,
        string? candidateDiff,
        string contextMap,
        ResolvedOutputLanguage outputLanguage,
        string? reviewFindings = null,
        string? ownerGuidance = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetBranch);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetCommitSha);
        ArgumentNullException.ThrowIfNull(conflictingFiles);
        ArgumentException.ThrowIfNullOrWhiteSpace(contextMap);
        ArgumentNullException.ThrowIfNull(outputLanguage);

        var sb = new StringBuilder();
        sb.AppendLine("You are the Developer agent resolving an integration conflict on the target branch.")
            .AppendLine("CRITICAL DUAL-PRESERVATION CONTRACT:")
            .AppendLine("1. Preserve BOTH the upstream changes on the target branch AND all requirements of this Task.")
            .AppendLine("2. NEVER silently drop, revert, overwrite, or weaken either side's functionality or tests.")
            .AppendLine("3. Remove all Git conflict markers (`<<<<<<<`, `=======`, `>>>>>>>`) from every file.")
            .AppendLine("4. If upstream changes and this Task are functionally incompatible or mutually exclusive,")
            .AppendLine("   DO NOT guess — return `outcome`: \"FunctionalConflict\" with a clear `conflictExplanation`.")
            .AppendLine("5. Otherwise, resolve cleanly and return `outcome`: \"Resolved\" with a `commitMessage`.")
            .AppendLine("Return ONLY valid JSON matching the requested schema.")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture,
                $"Write `summary` and `conflictExplanation` in {outputLanguage.InstructionName} (`{outputLanguage.CultureTag}`).")
            .AppendLine()
            .AppendLine(contextMap.Trim())
            .AppendLine()
            .AppendLine("## Task Contract")
            .AppendLine(CultureInfo.InvariantCulture, $"- Title: {definition.Title}")
            .AppendLine(CultureInfo.InvariantCulture, $"- Objective: {definition.Objective}")
            .AppendLine(CultureInfo.InvariantCulture, $"- Target Branch: `{targetBranch}` (`{targetCommitSha}`)")
            .AppendLine("- Acceptance Criteria:");

        foreach (var item in definition.AcceptanceCriteria)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"  - `{item.Id}` [{item.Kind}]: {item.Outcome}");
        }

        if (conflictingFiles.Count > 0)
        {
            sb.AppendLine()
                .AppendLine("## Conflicting Files");
            foreach (var file in conflictingFiles)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"- `{file}`");
            }
        }

        if (!string.IsNullOrWhiteSpace(failureDigest))
        {
            sb.AppendLine()
                .AppendLine("## Post-Rebase Verification / CI Failure Digest")
                .AppendLine(failureDigest.Trim());
        }

        if (!string.IsNullOrWhiteSpace(ownerGuidance))
        {
            sb.AppendLine()
                .AppendLine("## Owner Decision / Guidance (Must Follow)")
                .AppendLine(ownerGuidance.Trim());
        }

        if (!string.IsNullOrWhiteSpace(reviewFindings))
        {
            sb.AppendLine()
                .AppendLine("## Reviewer Findings to Address")
                .AppendLine(reviewFindings.Trim());
        }

        if (!string.IsNullOrWhiteSpace(upstreamSummary))
        {
            sb.AppendLine()
                .AppendLine("## Upstream Target Branch Commits (Must Be Preserved)")
                .AppendLine("```text")
                .AppendLine(upstreamSummary.Trim())
                .AppendLine("```");
        }

        if (!string.IsNullOrWhiteSpace(upstreamDiff))
        {
            sb.AppendLine()
                .AppendLine("## Upstream Target Branch Diff (Must Be Preserved)")
                .AppendLine("```diff")
                .AppendLine(upstreamDiff.Trim())
                .AppendLine("```");
        }

        if (!string.IsNullOrWhiteSpace(candidateDiff))
        {
            sb.AppendLine()
                .AppendLine("## This Task's Prior Candidate Diff (Must Be Preserved)")
                .AppendLine("```diff")
                .AppendLine(candidateDiff.Trim())
                .AppendLine("```");
        }

        return sb.ToString().TrimEnd();
    }

    public static string BuildCiFailureFix(
        TaskDefinition definition,
        string targetBranch,
        string commitSha,
        string? failureDigest,
        string contextMap,
        ResolvedOutputLanguage outputLanguage,
        string? ownerGuidance = null,
        string? reviewFindings = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetBranch);
        ArgumentException.ThrowIfNullOrWhiteSpace(commitSha);
        ArgumentException.ThrowIfNullOrWhiteSpace(contextMap);
        ArgumentNullException.ThrowIfNull(outputLanguage);

        var sb = new StringBuilder();
        sb.AppendLine("You are the Developer agent fixing a remote CI / verification check failure on this Task's branch.")
            .AppendLine("1. Preserve all requirements and acceptance criteria of this Task.")
            .AppendLine("2. Diagnose and fix the CI failure cleanly with minimal, focused changes.")
            .AppendLine("3. If the failure is caused by an external requirement or ambiguity that cannot be resolved in code,")
            .AppendLine("   return `outcome`: \"FunctionalConflict\" with a clear `conflictExplanation`.")
            .AppendLine("4. Otherwise, fix the issue and return `outcome`: \"Resolved\" with a `commitMessage`.")
            .AppendLine("Return ONLY valid JSON matching the requested schema.")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture,
                $"Write `summary` and `conflictExplanation` in {outputLanguage.InstructionName} (`{outputLanguage.CultureTag}`).")
            .AppendLine()
            .AppendLine(contextMap.Trim())
            .AppendLine()
            .AppendLine("## Task Contract")
            .AppendLine(CultureInfo.InvariantCulture, $"- Title: {definition.Title}")
            .AppendLine(CultureInfo.InvariantCulture, $"- Objective: {definition.Objective}")
            .AppendLine(CultureInfo.InvariantCulture, $"- Target Branch: `{targetBranch}` (`{commitSha}`)")
            .AppendLine("- Acceptance Criteria:");

        foreach (var item in definition.AcceptanceCriteria)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"  - `{item.Id}` [{item.Kind}]: {item.Outcome}");
        }

        if (!string.IsNullOrWhiteSpace(failureDigest))
        {
            sb.AppendLine()
                .AppendLine("## Remote CI Failure Digest")
                .AppendLine(failureDigest.Trim());
        }

        if (!string.IsNullOrWhiteSpace(ownerGuidance))
        {
            sb.AppendLine()
                .AppendLine("## Owner Decision / Guidance (Must Follow)")
                .AppendLine(ownerGuidance.Trim());
        }

        if (!string.IsNullOrWhiteSpace(reviewFindings))
        {
            sb.AppendLine()
                .AppendLine("## Verification / Review Notes")
                .AppendLine(reviewFindings.Trim());
        }

        return sb.ToString().TrimEnd();
    }
}