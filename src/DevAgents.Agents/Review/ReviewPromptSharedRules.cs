// -----------------------------------------------------------------------
// <copyright file="ReviewPromptSharedRules.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text;

namespace DevAgents.Agents.Review;

internal static class ReviewPromptSharedRules
{
    public static void AppendCorePrinciples(StringBuilder sb)
    {
        sb.AppendLine("## Review Checklist & Principles")
            .AppendLine(
                "1. **Correctness & Edge Cases** (`CodeDefect`): Check null/empty handling, boundary conditions, "
                + "async cancellation, disposal, and error paths.")
            .AppendLine(
                "2. **Architecture & Contract Integrity** (`Architecture`): Verify layer boundaries, DTO/API "
                + "compatibility, and unintended behavioral regressions.")
            .AppendLine(
                "3. **Security & Data Safety** (`CodeDefect`): Watch for credential leakage, injection, path traversal, "
                + "permission gaps, and destructive writes.")
            .AppendLine(
                "4. **Completeness & Unmet Requirements** (`MissingRequirement` + `missingItems`): Identify any "
                + "acceptance criteria, PR/MR checklist items, or promised behaviors not yet implemented.")
            .AppendLine(
                "5. **Verification & Test Coverage** (`MissingVerification`): Flag missing tests for critical "
                + "behavior or misleading assertions; avoid style trivia.");
    }

    public static void AppendFindingAndMissingItemSchemaRules(StringBuilder sb)
    {
        sb.AppendLine("- `summary`: concise high-level assessment covering what is solid, what has defects, and what is still missing.")
            .AppendLine("- `findings`: concrete code/requirement issues found in this change. For each finding:")
            .AppendLine(
                "  - `category`: `CodeDefect`, `Architecture`, `MissingRequirement`, `MissingVerification`, "
                + "or `ThreadFollowUp`.")
            .AppendLine("  - `severity`: `Blocking`, `Warning`, `Suggestion`, or `Nit`.")
            .AppendLine("  - `filePath`: repository-relative path matching the diff.")
            .AppendLine("  - `diffSide`: `Right` (new/added/context line), `Left` (removed line), or `General` (file/PR-level).")
            .AppendLine("  - `startLine` / `endLine`: 1-based line numbers on the chosen `diffSide` (or null for `General`).")
            .AppendLine("  - `title`: concise 5-12 word issue headline.")
            .AppendLine("  - `summary`: clear explanation of the problem and impact.")
            .AppendLine("  - `suggestedFix`: optional concrete fix snippet or recommendation.")
            .AppendLine("  - `fingerprint`: stable short identifier combining file, side, and topic for deduplication.")
            .AppendLine(
                "- `missingItems`: concise bulleted strings for unmet requirements, unchecked checklist items, "
                + "missing tests, or incomplete follow-ups (empty array if everything is complete).");
    }
}