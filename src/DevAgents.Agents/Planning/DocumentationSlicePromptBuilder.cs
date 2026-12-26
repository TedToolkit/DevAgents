// -----------------------------------------------------------------------
// <copyright file="DocumentationSlicePromptBuilder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Planning;

public static class DocumentationSlicePromptBuilder
{
    public static string Build(
        TaskDefinition definition,
        TaskImplementationSlice slice,
        IReadOnlyList<string> targetFiles,
        string contextMap,
        ResolvedOutputLanguage outputLanguage,
        IReadOnlyList<string>? passedSliceSummaries = null,
        string? failureDigest = null,
        string? wipPatchSummary = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(slice);
        ArgumentNullException.ThrowIfNull(targetFiles);
        ArgumentException.ThrowIfNullOrWhiteSpace(slice.Title);
        ArgumentException.ThrowIfNullOrWhiteSpace(slice.Objective);
        ArgumentException.ThrowIfNullOrWhiteSpace(contextMap);
        ArgumentNullException.ThrowIfNull(outputLanguage);

        if (targetFiles.Count == 0 && definition.Scope.Count == 0)
        {
            throw new ArgumentException(
                "At least one target file or scope entry is required for documentation execution.", nameof(targetFiles));
        }

        var sb = new StringBuilder();
        sb.AppendLine("You are the Developer agent executing a Documentation slice inside an isolated Git worktree.")
            .AppendLine("Coalesce fact-checking, authoring, and self-polish into this single turn.")
            .AppendLine("Frame rule: ONLY modify documentation files within the authorized target paths.")
            .AppendLine("Do NOT modify production code, tests, or `.devagents/`.")
            .AppendLine("Do NOT run git commit, push, or PR commands—the deterministic Harness handles commits and verification.")
            .AppendLine("End your response with one line: `COMMIT_MESSAGE: docs(<scope>): <concise subject>` summarizing the file change.")
            .AppendLine()
            .AppendLine("Language requirements:")
            .AppendLine(CultureInfo.InvariantCulture,
                $"- Follow repository conventions for edited documents; write your execution summary in {outputLanguage.InstructionName} (`{outputLanguage.CultureTag}`).")
            .AppendLine()
            .AppendLine(contextMap.Trim())
            .AppendLine()
            .AppendLine("## Task Summary")
            .AppendLine(CultureInfo.InvariantCulture, $"- Title: {definition.Title}")
            .AppendLine(CultureInfo.InvariantCulture, $"- Objective: {definition.Objective}");

        if (definition.Constraints.Count > 0)
        {
            sb.AppendLine("- Constraints:");
            foreach (var constraint in definition.Constraints)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - {constraint}");
            }
        }

        sb.AppendLine()
            .AppendLine("## Current Slice")
            .AppendLine(CultureInfo.InvariantCulture, $"- Slice #{slice.Id}: {slice.Title}")
            .AppendLine(CultureInfo.InvariantCulture, $"- Objective: {slice.Objective}");

        if (targetFiles.Count > 0)
        {
            sb.AppendLine("- Authorized Target Files:");
            foreach (var file in targetFiles)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - `{file}`");
            }
        }
        else
        {
            sb.AppendLine("- Authorized Scope:");
            foreach (var scopeItem in definition.Scope)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - {scopeItem}");
            }
        }

        var boundCriteria = definition.AcceptanceCriteria
            .Where(criterion => slice.CriterionIds.Contains(criterion.Id, StringComparer.Ordinal))
            .ToArray();
        if (boundCriteria.Length > 0)
        {
            sb.AppendLine("- Bound Acceptance Criteria:");
            foreach (var criterion in boundCriteria)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - `{criterion.Id}`: {criterion.Outcome}");
            }
        }

        if (passedSliceSummaries is { Count: > 0, })
        {
            sb.AppendLine()
                .AppendLine("## Compact Handoff from Completed Slices");
            foreach (var item in passedSliceSummaries)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"- {item}");
            }
        }

        if (!string.IsNullOrWhiteSpace(wipPatchSummary))
        {
            sb.AppendLine()
                .AppendLine("## Resumed Interrupted Work Summary")
                .AppendLine(wipPatchSummary.Trim());
        }

        if (!string.IsNullOrWhiteSpace(failureDigest))
        {
            sb.AppendLine()
                .AppendLine("## Deterministic Verification Failure Digest (Fix Required)")
                .AppendLine(failureDigest.Trim());
        }

        return sb.ToString().TrimEnd();
    }
}