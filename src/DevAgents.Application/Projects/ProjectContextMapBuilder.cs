// -----------------------------------------------------------------------
// <copyright file="ProjectContextMapBuilder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Projects;

public static class ProjectContextMapBuilder
{
    public const int LAYER2_FALLBACK_MAX_BYTES = 48_000;

    private static readonly string[] _verificationScriptCandidates =
    [
        "build/verify.ps1",
        "build/verify.sh",
        "scripts/verify.ps1",
        "scripts/verify.sh",
    ];

    private static readonly (ProjectContextCategory Category, RepositoryPlatform? Platform, string[] CandidateRules)[]
        _defaultCandidateRules =
    [
        (ProjectContextCategory.Product, null, ["/README.md", "docs/product/**",]),
        (ProjectContextCategory.Principles, null, ["AGENTS.md", "CLAUDE.md", "docs/principles/**", ".editorconfig",]),
        (ProjectContextCategory.Architecture, null, ["docs/architecture/**", "docs/adr/**", "docs/design/**",]),
        (ProjectContextCategory.Testing, null, ["docs/development/verification.md", "docs/testing/**",]),
        (ProjectContextCategory.Issues, null, ["docs/issues/**", "docs/development/issues.md",]),
        (ProjectContextCategory.Issues, RepositoryPlatform.GitHub,
            [".github/ISSUE_TEMPLATE/**", ".github/ISSUE_TEMPLATE.md", "ISSUE_TEMPLATE.md",]),
        (ProjectContextCategory.Issues, RepositoryPlatform.GitLab, [".gitlab/issue_templates/**",]),
        (ProjectContextCategory.Delivery, null, ["docs/development/commits.md", "CONTRIBUTING.md",]),
        (ProjectContextCategory.Delivery, RepositoryPlatform.GitHub,
            [".github/PULL_REQUEST_TEMPLATE.md", ".github/PULL_REQUEST_TEMPLATE/**",]),
        (ProjectContextCategory.Delivery, RepositoryPlatform.GitLab, [".gitlab/merge_request_templates/**",]),
    ];

    public static ProjectSetupConfiguration DetectDefaults(IReadOnlyList<string> treePaths, RepositoryPlatform? platform = null)
    {
        ArgumentNullException.ThrowIfNull(treePaths);

        var pathSet = new HashSet<string>(treePaths, StringComparer.Ordinal);
        var script = _verificationScriptCandidates.FirstOrDefault(pathSet.Contains);

        var buckets = new Dictionary<ProjectContextCategory, List<string>>();
        foreach (var category in Enum.GetValues<ProjectContextCategory>())
        {
            buckets[category] = [];
        }

        foreach (var (category, rulePlatform, candidates) in _defaultCandidateRules)
        {
            if (rulePlatform is not null && platform is not null && rulePlatform != platform)
            {
                continue;
            }

            foreach (var rule in candidates)
            {
                var match = GitIgnoreMatcher.Match(treePaths, [rule,]);
                if (match.MatchedPaths.Count > 0)
                {
                    buckets[category].Add(rule);
                }
            }
        }

        return new(
            script,
            buckets[ProjectContextCategory.Product],
            buckets[ProjectContextCategory.Principles],
            buckets[ProjectContextCategory.Architecture],
            buckets[ProjectContextCategory.Testing],
            buckets[ProjectContextCategory.Delivery],
            buckets[ProjectContextCategory.Other],
            Issues: buckets[ProjectContextCategory.Issues]);
    }

    public static string? ExtractSummary(string path, string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }

        if (IsYamlPath(path))
        {
            return ExtractYamlSummary(content);
        }

        if (!IsMarkdownPath(path))
        {
            return null;
        }

        var lines = content.TrimStart('\uFEFF').Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var index = 0;

        if (lines.Length > 0 && lines[0].Trim() == "---")
        {
            index = 1;
            string? frontmatterSummary = null;
            while (index < lines.Length && lines[index].Trim() != "---")
            {
                var line = lines[index].Trim();
                if (TryExtractFrontmatterField(line, "description:", out var desc)
                    || TryExtractFrontmatterField(line, "summary:", out desc)
                    || TryExtractFrontmatterField(line, "title:", out desc))
                {
                    frontmatterSummary ??= desc;
                }

                index++;
            }

            if (frontmatterSummary is not null)
            {
                return NormalizeSummary(frontmatterSummary);
            }

            index++;
        }

        for (; index < lines.Length; index++)
        {
            var trimmed = lines[index].Trim();
            if (trimmed.StartsWith("# ", StringComparison.Ordinal))
            {
                return NormalizeSummary(trimmed[2..]);
            }
        }

        return null;
    }

    public static bool IsMarkdownPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsYamlPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsSummaryReadablePath(string path)
    {
        return IsMarkdownPath(path) || IsYamlPath(path);
    }

    public static string? NormalizePrompt(string? prompt)
    {
        return string.IsNullOrWhiteSpace(prompt)
            ? null
            : prompt.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
    }

    public static string BuildContextMap(
        string branch,
        string? revision,
        bool revisionAvailable,
        string? verificationScriptPath,
        bool verificationScriptPresent,
        IReadOnlyList<ProjectContextCategoryObservation> categories,
        string? verificationPrompt = null)
    {
        ArgumentNullException.ThrowIfNull(categories);
        var sb = new StringBuilder();
        var shortSha = !string.IsNullOrWhiteSpace(revision) && revision.Length > 10 ? revision[..10] : revision ?? "unavailable";
        var scriptSummary = "not configured";
        if (!string.IsNullOrWhiteSpace(verificationScriptPath))
        {
            if (!revisionAvailable)
            {
                scriptSummary = $"`{verificationScriptPath}` (unverified; target revision unavailable)";
            }
            else
            {
                scriptSummary = verificationScriptPresent
                    ? $"`{verificationScriptPath}` (present)"
                    : $"`{verificationScriptPath}` (missing at target revision)";
            }
        }

        sb.AppendLine(CultureInfo.InvariantCulture,
            $"Branch: `{branch}` (`{(revisionAvailable ? shortSha : "unavailable")}`) · Verification script: {scriptSummary}");

        var normalizedVerificationPrompt = NormalizePrompt(verificationPrompt);
        if (normalizedVerificationPrompt is not null)
        {
            sb.AppendLine();
            AppendBlockquote(sb, normalizedVerificationPrompt);
        }

        var hasAnyCategory = false;
        foreach (var category in categories)
        {
            var normalizedPrompt = NormalizePrompt(category.Prompt);
            if (category.Matches.Count == 0 && normalizedPrompt is null)
            {
                continue;
            }

            hasAnyCategory = true;
            var heading = category.Matches.Count > 0
                ? $"**{CategoryHeading(category.Category)}** ({category.Matches.Count})"
                : $"**{CategoryHeading(category.Category)}**";
            sb.AppendLine()
                .AppendLine(heading);
            if (normalizedPrompt is not null)
            {
                sb.AppendLine();
                AppendBlockquote(sb, normalizedPrompt);
                if (category.Matches.Count > 0)
                {
                    sb.AppendLine();
                }
            }

            var shown = category.Matches.Take(GitIgnoreMatcher.LAYER0_ENTRY_CAP).ToArray();
            foreach (var match in shown)
            {
                var line = new StringBuilder();
                line.Append(CultureInfo.InvariantCulture, $"- `{match.Path}`");
                if (!string.IsNullOrWhiteSpace(match.Title))
                {
                    line.Append(CultureInfo.InvariantCulture, $" — {match.Title}");
                }

                if (match.IsOversized)
                {
                    line.Append(" [oversized]");
                }
                else if (match.IsBinary)
                {
                    line.Append(" [binary]");
                }

                sb.AppendLine(line.ToString());
            }

            if (category.Matches.Count > shown.Length)
            {
                var remaining = category.Matches.Count - shown.Length;
                var directoryCount = category.Matches.Skip(shown.Length)
                    .Select(item => Path.GetDirectoryName(item.Path)?.Replace('\\', '/') ?? ".")
                    .Distinct(StringComparer.Ordinal)
                    .Count();
                sb.AppendLine(CultureInfo.InvariantCulture,
                    $"- ... and {remaining} more file(s) across {directoryCount} directory(ies).");
            }
        }

        if (!hasAnyCategory && normalizedVerificationPrompt is null)
        {
            sb.AppendLine()
                .AppendLine(revisionAvailable
                    ? "- No categorized context documents configured."
                    : "- Target branch revision is unavailable in the local checkout; file rules will be evaluated once fetched.");
        }

        return sb.ToString().TrimEnd();
    }

    public static string RoleRoutingHint(ProjectContextRole role)
    {
        return role switch
        {
            ProjectContextRole.Chat =>
                "Prioritize `Product` and `Principles` (check `Architecture` when discussing design or scope, "
                + "and `Issues` when drafting or triaging Issues). Read full files on demand via read-only tools.",
            ProjectContextRole.IssueAuthor =>
                "Prioritize `Issues` (Issue templates and authoring guidelines), `Product`, and `Principles` "
                + "(check `Architecture` for component boundaries). Follow repository Issue templates and authoring instructions "
                + "when drafting Issues. Read full files on demand via read-only tools.",
            ProjectContextRole.IssueAnalyst =>
                "Prioritize `Product` and `Principles` (check `Architecture` for component boundaries). "
                + "Read full files on demand via read-only tools.",
            ProjectContextRole.Planner =>
                "Prioritize `Product`, `Principles`, and `Architecture` (check `Testing` and the verification script "
                + "for proof expectations). Read full files on demand.",
            ProjectContextRole.Architect =>
                "Prioritize `Architecture` and `Principles` (check `Product` for intent and `Testing` "
                + "for verification boundaries). Read full files on demand.",
            ProjectContextRole.Developer =>
                "Prioritize `Architecture` and `Principles` (check `Product` for intent and `Testing` / "
                + "verification script for checks). Read full files on demand.",
            ProjectContextRole.TestEngineer =>
                "Prioritize `Testing` and the configured verification script, plus `Principles`. Use filenames and summaries "
                + "in the Context Map to pick unit vs. acceptance guides per stage.",
            ProjectContextRole.Reviewer =>
                "Prioritize `Principles`, `Architecture`, `Product`, and `Testing`. Read full files on demand to verify compliance.",
            ProjectContextRole.Delivery =>
                "Prioritize `Delivery` for commit message, squash, PR/MR, and Issue conventions. Read full files on demand.",
            _ => "Read relevant documents from the Repository Context Map on demand.",
        };
    }

    public static IReadOnlyList<ProjectContextCategory> PrimaryCategoriesFor(ProjectContextRole role)
    {
        return role switch
        {
            ProjectContextRole.Chat => [ProjectContextCategory.Product, ProjectContextCategory.Principles,],
            ProjectContextRole.IssueAnalyst =>
                [ProjectContextCategory.Product, ProjectContextCategory.Principles, ProjectContextCategory.Architecture,],
            ProjectContextRole.Planner =>
                [ProjectContextCategory.Product, ProjectContextCategory.Principles, ProjectContextCategory.Architecture,],
            ProjectContextRole.Architect => [ProjectContextCategory.Architecture, ProjectContextCategory.Principles,],
            ProjectContextRole.Developer => [ProjectContextCategory.Architecture, ProjectContextCategory.Principles,],
            ProjectContextRole.TestEngineer => [ProjectContextCategory.Testing, ProjectContextCategory.Principles,],
            ProjectContextRole.Reviewer =>
            [
                ProjectContextCategory.Principles,
                ProjectContextCategory.Architecture,
                ProjectContextCategory.Product,
                ProjectContextCategory.Testing,
            ],
            ProjectContextRole.Delivery => [ProjectContextCategory.Delivery,],
            ProjectContextRole.IssueAuthor =>
            [
                ProjectContextCategory.Issues,
                ProjectContextCategory.Product,
                ProjectContextCategory.Principles,
                ProjectContextCategory.Architecture,
            ],
            _ => [ProjectContextCategory.Product, ProjectContextCategory.Principles,],
        };
    }

    public static string BuildPromptContext(
        ProjectSetupObservation setup,
        ProjectContextRole role,
        bool hasReadTools = true,
        IReadOnlyDictionary<string, string>? fallbackInlinedFiles = null)
    {
        ArgumentNullException.ThrowIfNull(setup);

        var sb = new StringBuilder();
        if (!setup.ContextMapPreview.StartsWith("## ", StringComparison.Ordinal))
        {
            sb.AppendLine("## Repository Context Map")
                .AppendLine();
        }

        sb.AppendLine(setup.ContextMapPreview)
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"Routing hint ({role}): {RoleRoutingHint(role)}");

        if (!hasReadTools && fallbackInlinedFiles is { Count: > 0, })
        {
            var remaining = LAYER2_FALLBACK_MAX_BYTES;
            var primary = PrimaryCategoriesFor(role);
            var orderedPaths = primary
                .SelectMany(category => setup.Categories.FirstOrDefault(item => item.Category == category)?.Matches ?? [])
                .Select(match => match.Path)
                .Distinct(StringComparer.Ordinal);
            foreach (var path in orderedPaths)
            {
                if (!fallbackInlinedFiles.TryGetValue(path, out var text) || string.IsNullOrEmpty(text))
                {
                    continue;
                }

                var byteCount = Encoding.UTF8.GetByteCount(text);
                if (byteCount > remaining)
                {
                    continue;
                }

                remaining -= byteCount;
                sb.AppendLine()
                    .AppendLine(CultureInfo.InvariantCulture, $"--- {path} ---")
                    .AppendLine(text);
            }
        }

        return sb.ToString().TrimEnd();
    }

    public static string ComputeContextDigest(
        string branch,
        string? revision,
        ProjectSetupConfiguration configuration,
        string? verificationScriptPath,
        string? verificationScriptBlobSha,
        IReadOnlyList<ProjectContextCategoryObservation> categories)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(categories);
        _ = revision;
        var sb = new StringBuilder();
        sb.AppendLine(branch)
            .AppendLine(verificationScriptPath ?? "")
            .AppendLine(verificationScriptBlobSha ?? "")
            .AppendLine(CultureInfo.InvariantCulture, $"VP:{NormalizePrompt(configuration.VerificationPrompt) ?? ""}");
        foreach (var category in Enum.GetValues<ProjectContextCategory>())
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"[{category}]")
                .AppendLine(CultureInfo.InvariantCulture, $"P:{NormalizePrompt(configuration.PromptFor(category)) ?? ""}");
            foreach (var pattern in configuration.PatternsFor(category))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"R:{pattern}");
            }

            var observation = categories.FirstOrDefault(item => item.Category == category);
            if (observation is null)
            {
                continue;
            }

            foreach (var match in observation.Matches.OrderBy(item => item.Path, StringComparer.Ordinal))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"M:{match.Path}:{match.BlobSha}");
            }
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    private static void AppendBlockquote(StringBuilder sb, string markdown)
    {
        foreach (var line in markdown.Split('\n'))
        {
            if (line.Length == 0)
            {
                sb.AppendLine(">");
            }
            else
            {
                sb.Append("> ").AppendLine(line);
            }
        }
    }

    private static string CategoryHeading(ProjectContextCategory category)
    {
        return category switch
        {
            ProjectContextCategory.Product => "Product",
            ProjectContextCategory.Principles => "Principles",
            ProjectContextCategory.Architecture => "Architecture",
            ProjectContextCategory.Testing => "Testing",
            ProjectContextCategory.Delivery => "Delivery",
            ProjectContextCategory.Other => "Other",
            ProjectContextCategory.Issues => "Issues",
            _ => category.ToString(),
        };
    }

    private static bool TryExtractFrontmatterField(string line, string prefix, out string? value)
    {
        value = null;
        if (!line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var raw = line[prefix.Length..].Trim().Trim('"', '\'');
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        value = raw;
        return true;
    }

    private static string? ExtractYamlSummary(string content)
    {
        var lines = content.TrimStart('\uFEFF').Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        string? name = null;
        string? description = null;
        string? title = null;
        foreach (var rawLine in lines)
        {
            if (rawLine.Length == 0 || char.IsWhiteSpace(rawLine[0]))
            {
                continue;
            }

            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            if (TryExtractFrontmatterField(line, "name:", out var foundName))
            {
                name ??= foundName;
            }
            else if (TryExtractFrontmatterField(line, "description:", out var foundDescription))
            {
                description ??= foundDescription;
            }
            else if (TryExtractFrontmatterField(line, "title:", out var foundTitle))
            {
                title ??= foundTitle;
            }
        }

        if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(description))
        {
            return NormalizeSummary($"{name} — {description}");
        }

        var single = name ?? description ?? title;
        return single is null ? null : NormalizeSummary(single);
    }

    private static string NormalizeSummary(string value)
    {
        var collapsed = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return collapsed.Length > 120 ? collapsed[..117] + "..." : collapsed;
    }
}