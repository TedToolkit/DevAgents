// -----------------------------------------------------------------------
// <copyright file="PullRequestReviewPromptBuilder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Review;

public static class PullRequestReviewPromptBuilder
{
    public const int DEFAULT_MAX_DIFF_CHARS = 80_000;

    public static string Build(
        NativePullRequest pullRequest,
        ReviewSnapshot snapshot,
        string contextMap,
        ResolvedOutputLanguage outputLanguage,
        IReadOnlyList<ReviewRound>? priorRounds = null,
        int maxDiffChars = DEFAULT_MAX_DIFF_CHARS,
        bool hasIsolatedWorktree = false)
    {
        ArgumentNullException.ThrowIfNull(pullRequest);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentException.ThrowIfNullOrWhiteSpace(contextMap);
        ArgumentNullException.ThrowIfNull(outputLanguage);

        var sb = new StringBuilder();
        sb.AppendLine("You are the independent Reviewer agent performing a lightweight Pull/Merge Request code review.")
            .AppendLine("This is a READ-ONLY review stage. Do NOT modify files, stage changes, or execute write commands.")
            .AppendLine("Evaluate correctness, regressions, edge cases, security/safety, architecture boundaries, and tests.")
            .AppendLine("Return ONLY valid JSON matching the requested TaskReviewPayload schema.")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture,
                $"Write `summary`, finding `title`/`summary`/`suggestedFix`, and thread `evidenceSummary` in {outputLanguage.InstructionName} (`{outputLanguage.CultureTag}`).")
            .AppendLine()
            .AppendLine("## Review Checklist & Principles")
            .AppendLine(
                "1. **Correctness & Edge Cases**: Check null/empty handling, boundary conditions, async cancellation, "
                + "disposal, and error paths.")
            .AppendLine(
                "2. **Architecture & Contract Integrity**: Verify layer boundaries, DTO/API compatibility, and "
                + "unintended behavioral regressions.")
            .AppendLine(
                "3. **Security & Data Safety**: Watch for credential leakage, injection, path traversal, permission gaps, "
                + "and destructive writes.")
            .AppendLine(
                "4. **Test Coverage & Verification**: Flag missing tests for critical behavior or misleading assertions; "
                + "avoid style trivia.")
            .AppendLine(
                "5. **Open Thread Verification**: Verify each open native thread against actual code before classifying "
                + "`Addressed`, `StillOpen`, or `Uncertain`.");

        if (hasIsolatedWorktree)
        {
            sb.AppendLine(
                "- **Isolated Worktree**: The PR/MR head revision is checked out read-only in the current working directory. "
                + "Inspect callers, interfaces, and tests beyond diff hunks as needed without modifying any file.");
        }

        sb.AppendLine()
            .AppendLine("## Output Rules")
            .AppendLine("- `verdict`: one of `Approve`, `Comment`, or `RequestChanges`.")
            .AppendLine("- `findings`: list concrete issues found in this diff. For each finding:")
            .AppendLine("  - `severity`: `Blocking`, `Warning`, `Suggestion`, or `Nit`.")
            .AppendLine("  - `filePath`: repository-relative path matching the diff.")
            .AppendLine("  - `diffSide`: `Right` (new/added/context line), `Left` (removed line), or `General` (file/PR-level).")
            .AppendLine("  - `startLine` / `endLine`: 1-based line numbers on the chosen `diffSide` (or null for `General`).")
            .AppendLine("  - `title`: concise 5-12 word issue headline.")
            .AppendLine("  - `summary`: clear explanation of the problem and impact.")
            .AppendLine("  - `suggestedFix`: optional concrete fix snippet or recommendation.")
            .AppendLine("  - `fingerprint`: stable short identifier combining file, side, and topic for deduplication.")
            .AppendLine("- `threadEvaluations`: evaluate EVERY open native review thread listed below:")
            .AppendLine("  - `threadId`: exact ThreadId from the Open Native Review Threads section.")
            .AppendLine("  - `status`: `Addressed` (with concrete code evidence in the diff), `StillOpen`, or `Uncertain`.")
            .AppendLine("  - `evidenceSummary`: concise justification referencing file/line or remaining gap.")
            .AppendLine()
            .AppendLine(contextMap.Trim())
            .AppendLine()
            .AppendLine("## Pull / Merge Request")
            .AppendLine(CultureInfo.InvariantCulture, $"- Number: #{pullRequest.Number}")
            .AppendLine(CultureInfo.InvariantCulture, $"- Title: {pullRequest.Title}")
            .AppendLine(CultureInfo.InvariantCulture, $"- Branches: `{pullRequest.SourceBranch}` -> `{pullRequest.TargetBranch}`")
            .AppendLine(CultureInfo.InvariantCulture, $"- Base SHA: `{snapshot.BaseSha}`")
            .AppendLine(CultureInfo.InvariantCulture, $"- Head SHA: `{snapshot.HeadSha}`");

        if (!string.IsNullOrWhiteSpace(pullRequest.Body))
        {
            var body = pullRequest.Body.Trim();
            if (body.Length > 4000)
            {
                body = $"{body[..4000]}\n...[truncated]";
            }

            sb.AppendLine()
                .AppendLine("### Description")
                .AppendLine(body);
        }

        if (priorRounds is { Count: > 0, })
        {
            var previous = priorRounds[^1];
            if (previous.Findings.Count > 0)
            {
                sb.AppendLine()
                    .AppendLine(CultureInfo.InvariantCulture,
                        $"## Prior Round r{previous.RoundNumber} Findings (avoid duplicates if already fixed)");
                foreach (var finding in previous.Findings.Take(25))
                {
                    sb.AppendLine(CultureInfo.InvariantCulture,
                        $"- [{finding.Severity}] `{finding.FilePath}` ({finding.Fingerprint}): {finding.Title}");
                }
            }
        }

        var openThreads = snapshot.Threads.Where(t => t.State == ReviewThreadState.Open).ToArray();
        if (openThreads.Length > 0)
        {
            sb.AppendLine()
                .AppendLine("## Open Native Review Threads");
            foreach (var thread in openThreads)
            {
                var location = "General";
                if (!string.IsNullOrWhiteSpace(thread.FilePath))
                {
                    location = thread.Line is { } line
                        ? $"{thread.FilePath}:{line} ({thread.Side})"
                        : thread.FilePath;
                }

                var author = thread.Author?.Login ?? "reviewer";
                var firstComment = thread.Comments.Count > 0 ? thread.Comments[0].Body.Trim() : "";
                if (firstComment.Length > 500)
                {
                    firstComment = $"{firstComment[..500]}...";
                }

                sb.AppendLine(CultureInfo.InvariantCulture,
                    $"- ThreadId=`{thread.ThreadId}` | Location=`{location}` | Author=`@{author}` | Comment: {firstComment}");
            }
        }

        sb.AppendLine()
            .AppendLine("## Changed Files");
        foreach (var file in snapshot.Files)
        {
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"- `{file.Path}` [{file.Status}] (+{file.Insertions} / -{file.Deletions})");
        }

        sb.AppendLine()
            .AppendLine("## Unified Diffs");
        var remaining = Math.Max(4000, maxDiffChars);
        foreach (var file in snapshot.Files)
        {
            if (remaining <= 0)
            {
                sb.AppendLine("... [Remaining file diffs omitted due to prompt budget]");
                break;
            }

            if (file.IsBinary || string.IsNullOrWhiteSpace(file.UnifiedDiff))
            {
                continue;
            }

            sb.AppendLine(CultureInfo.InvariantCulture, $"### {file.Path}")
                .AppendLine("```diff");
            var patch = file.UnifiedDiff.Trim();
            if (patch.Length > remaining)
            {
                sb.AppendLine(patch[..remaining])
                    .AppendLine("... [truncated]");
                remaining = 0;
            }
            else
            {
                sb.AppendLine(patch);
                remaining -= patch.Length;
            }

            sb.AppendLine("```");
        }

        return sb.ToString().TrimEnd();
    }
}