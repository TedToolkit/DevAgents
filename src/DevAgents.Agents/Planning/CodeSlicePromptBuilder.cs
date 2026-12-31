// -----------------------------------------------------------------------
// <copyright file="CodeSlicePromptBuilder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Planning;

public static class CodeSlicePromptBuilder
{
    public const string VERIFICATION_INSTRUCTIONS =
        "DevAgents runs restore, build and tests after your edits. Leave verification to the harness. "
        + "Do not run build or test commands, access user package settings, or create alternate SDK configurations. "
        + "Inspect the existing worktree and preserve pending changes. Report any checks still pending.";

    public static string BuildRed(
        TaskDefinition definition,
        TaskImplementationSlice slice,
        IReadOnlyList<string> targetFiles,
        string contextMap,
        ResolvedOutputLanguage outputLanguage,
        IReadOnlyList<string>? passedSliceSummaries = null,
        string? failureDigest = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(slice);
        ArgumentNullException.ThrowIfNull(targetFiles);
        ArgumentException.ThrowIfNullOrWhiteSpace(contextMap);
        ArgumentNullException.ThrowIfNull(outputLanguage);
        if (slice.CriterionIds.Count == 0)
        {
            throw new ArgumentException("Code Red stage requires at least one bound criterion ID.", nameof(slice));
        }

        var sb = new StringBuilder();
        sb.AppendLine("You are the Developer (Test Engineer) agent executing a TDD RED stage in an isolated worktree.")
            .AppendLine("If the sandbox cannot initialize, stop and report the exact error. Do not try another interpreter.")
            .AppendLine("Write failing unit/integration tests that express the slice's behavioral requirements.")
            .AppendLine("Frame rule: ONLY modify test files (`tests/`). Do NOT modify production source code.")
            .AppendLine("The tests MUST compile cleanly and fail on behavioral assertions (not build/fixture errors).")
            .AppendLine(VERIFICATION_INSTRUCTIONS)
            .AppendLine("End your response with one line: `COMMIT_MESSAGE: test(<scope>): <concise subject>` summarizing the test change.")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture,
                $"Write summary in {outputLanguage.InstructionName} (`{outputLanguage.CultureTag}`).")
            .AppendLine()
            .AppendLine(contextMap.Trim())
            .AppendLine()
            .AppendLine("## Task & Slice")
            .AppendLine(CultureInfo.InvariantCulture, $"- Task: {definition.Title}")
            .AppendLine(CultureInfo.InvariantCulture, $"- Slice #{slice.Id}: {slice.Title} — {slice.Objective}");

        AppendTargetFilesAndCriteria(sb, definition, slice, targetFiles);
        AppendOptionalHandoffAndFailure(sb, passedSliceSummaries, failureDigest);
        return sb.ToString().TrimEnd();
    }

    public static string BuildGreen(
        TaskDefinition definition,
        TaskImplementationSlice slice,
        IReadOnlyList<string> targetFiles,
        string contextMap,
        ResolvedOutputLanguage outputLanguage,
        string? redSummary = null,
        string? failureDigest = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(slice);
        ArgumentNullException.ThrowIfNull(targetFiles);
        ArgumentException.ThrowIfNullOrWhiteSpace(contextMap);
        ArgumentNullException.ThrowIfNull(outputLanguage);

        var sb = new StringBuilder();
        sb.AppendLine("You are the Developer agent executing a TDD GREEN stage in an isolated worktree.")
            .AppendLine("Implement clean, minimal production code so the failing Red tests and regression checks pass.")
            .AppendLine("Frame rule: Do NOT weaken or delete existing test assertions to make tests pass.")
            .AppendLine("Only if an approved criterion explicitly replaces a legacy behavior, update that obsolete expectation "
                + "with an equally strong check of the new behavior. Preserve all unrelated checks and explain the change.")
            .AppendLine(VERIFICATION_INSTRUCTIONS)
            .AppendLine("End your response with one line: `COMMIT_MESSAGE: feat(<scope>): <concise subject>` summarizing the change.")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture,
                $"Write summary in {outputLanguage.InstructionName} (`{outputLanguage.CultureTag}`).")
            .AppendLine()
            .AppendLine(contextMap.Trim())
            .AppendLine()
            .AppendLine("## Task & Slice")
            .AppendLine(CultureInfo.InvariantCulture, $"- Task: {definition.Title}")
            .AppendLine(CultureInfo.InvariantCulture, $"- Slice #{slice.Id}: {slice.Title} — {slice.Objective}");

        AppendTargetFilesAndCriteria(sb, definition, slice, targetFiles);
        if (!string.IsNullOrWhiteSpace(redSummary))
        {
            sb.AppendLine()
                .AppendLine("## Red Stage Outcome")
                .AppendLine(redSummary.Trim());
        }

        AppendOptionalHandoffAndFailure(sb, null, failureDigest);
        return sb.ToString().TrimEnd();
    }

    public static string BuildRefactor(
        TaskDefinition definition,
        TaskImplementationSlice slice,
        IReadOnlyList<string> targetFiles,
        string contextMap,
        ResolvedOutputLanguage outputLanguage,
        int round,
        string verification)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(slice);
        ArgumentNullException.ThrowIfNull(targetFiles);
        ArgumentException.ThrowIfNullOrWhiteSpace(contextMap);
        ArgumentNullException.ThrowIfNull(outputLanguage);

        var sb = new StringBuilder();
        sb.AppendLine("You are the Developer continuing the same slice in its TDD REFACTOR stage.")
            .AppendLine(CultureInfo.InvariantCulture, $"Round {round} of 2. The previous check passed: {verification}")
            .AppendLine("Review the implementation for needless complexity, duplication and unclear naming.")
            .AppendLine("Make only worthwhile, behavior-preserving improvements within this slice.")
            .AppendLine("Do not change tests, verification scripts, public behavior or unrelated files.")
            .AppendLine("If the code is already clear, leave it unchanged and explain why.")
            .AppendLine(VERIFICATION_INSTRUCTIONS)
            .AppendLine("If changed, end with COMMIT_MESSAGE: refactor(<scope>): <concise subject>.")
            .AppendLine(CultureInfo.InvariantCulture, $"Write the summary in {outputLanguage.InstructionName}.")
            .AppendLine(contextMap.Trim())
            .AppendLine(CultureInfo.InvariantCulture, $"Task: {definition.Title}. Slice #{slice.Id}: {slice.Title} — {slice.Objective}");
        AppendTargetFilesAndCriteria(sb, definition, slice, targetFiles);
        return sb.ToString().TrimEnd();
    }

    private static void AppendTargetFilesAndCriteria(
        StringBuilder sb, TaskDefinition definition, TaskImplementationSlice slice, IReadOnlyList<string> targetFiles)
    {
        if (targetFiles.Count > 0)
        {
            sb.AppendLine("- Target Files:");
            foreach (var file in targetFiles)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - `{file}`");
            }
        }

        var criteria = definition.AcceptanceCriteria
            .Where(item => slice.CriterionIds.Contains(item.Id, StringComparer.Ordinal))
            .ToArray();
        if (criteria.Length > 0)
        {
            sb.AppendLine("- Bound Acceptance Criteria:");
            foreach (var item in criteria)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - `{item.Id}` [{item.Kind}]: {item.Outcome}");
            }
        }
    }

    private static void AppendOptionalHandoffAndFailure(
        StringBuilder sb, IReadOnlyList<string>? passedSliceSummaries, string? failureDigest)
    {
        if (passedSliceSummaries is { Count: > 0, })
        {
            sb.AppendLine()
                .AppendLine("## Compact Handoff from Completed Slices");
            foreach (var item in passedSliceSummaries)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"- {item}");
            }
        }

        if (string.IsNullOrWhiteSpace(failureDigest))
        {
            return;
        }

        sb.AppendLine()
            .AppendLine("## Failure Digest (Fix Required)")
            .AppendLine(failureDigest.Trim());
    }
}