// -----------------------------------------------------------------------
// <copyright file="BranchAuditParser.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Chat;

public static class BranchAuditParser
{
    private const int MAX_CANDIDATES = 6;

    public static ParsedBranchAuditPlan ParsePlan(
        string rawResponse,
        string branch,
        string revision,
        IReadOnlyCollection<int> validOpenIssueNumbers)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawResponse);
        ArgumentException.ThrowIfNullOrWhiteSpace(branch);
        ArgumentNullException.ThrowIfNull(validOpenIssueNumbers);

        var candidateJson = UnwrapJsonFence(rawResponse.Trim());
        var parsed = JsonSerializer.Deserialize(candidateJson, BranchAuditJsonContext.Default.BranchAuditPlanResponse)
            ?? throw new InvalidDataException("Branch audit returned no structured plan.");

        var summary = string.IsNullOrWhiteSpace(parsed.Summary)
            ? throw new InvalidDataException("Branch audit returned an empty summary.")
            : parsed.Summary.Trim();

        var normalizedCandidates = new List<BranchAuditCandidate>();
        if (parsed.Candidates is { Count: > 0, })
        {
            var index = 0;
            foreach (var raw in parsed.Candidates)
            {
                if (raw is null || string.IsNullOrWhiteSpace(raw.Title) || string.IsNullOrWhiteSpace(raw.Problem))
                {
                    continue;
                }

                var evidence = raw.Evidence
                    ?.Where(item => !string.IsNullOrWhiteSpace(item))
                    .Select(item => item.Trim())
                    .Distinct(StringComparer.Ordinal)
                    .ToArray() ?? Array.Empty<string>();
                if (evidence.Length == 0)
                {
                    continue;
                }

                index++;
                var key = $"A{index.ToString(CultureInfo.InvariantCulture)}";
                var category = Enum.TryParse<BranchAuditCategory>(raw.Category?.Trim(), ignoreCase: true, out var parsedCategory)
                    && Enum.IsDefined(parsedCategory)
                    ? parsedCategory
                    : BranchAuditCategory.CodeSmell;
                var severity = Enum.TryParse<BranchAuditSeverity>(raw.Severity?.Trim(), ignoreCase: true, out var parsedSeverity)
                    && Enum.IsDefined(parsedSeverity)
                    ? parsedSeverity
                    : BranchAuditSeverity.Medium;
                var existingNumber = raw.ExistingIssueNumber is { } num && validOpenIssueNumbers.Contains(num)
                    ? (int?)num
                    : null;
                var scope = string.IsNullOrWhiteSpace(raw.ProposedScope)
                    ? raw.Problem.Trim()
                    : raw.ProposedScope.Trim();
                var recommended = existingNumber is null && raw.Recommended;

                normalizedCandidates.Add(new BranchAuditCandidate(
                    key,
                    category,
                    severity,
                    raw.Title.Trim(),
                    raw.Problem.Trim(),
                    evidence,
                    scope,
                    existingNumber,
                    recommended));

                if (normalizedCandidates.Count >= MAX_CANDIDATES)
                {
                    break;
                }
            }
        }

        var selectedKeys = (parsed.SelectedKeys ?? [])
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item.Trim().ToUpperInvariant())
            .Where(key => normalizedCandidates.Any(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var materialize = string.Equals(parsed.Action?.Trim(), "materialize_issues", StringComparison.OrdinalIgnoreCase)
            && selectedKeys.Length > 0;
        var followUp = string.IsNullOrWhiteSpace(parsed.FollowUpQuestion) ? null : parsed.FollowUpQuestion.Trim();
        var clarifying = ChatReplyParser.NormalizeQuestions(parsed.ClarifyingQuestions);

        return new(
            materialize,
            new BranchAuditPlan(branch, revision, summary, normalizedCandidates),
            selectedKeys,
            followUp,
            clarifying.Count > 0 ? clarifying : null);
    }

    public static IReadOnlyList<ParsedBranchAuditDraft> ParseDrafts(string rawResponse)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawResponse);
        var candidateJson = UnwrapJsonFence(rawResponse.Trim());
        var parsed = JsonSerializer.Deserialize(candidateJson, BranchAuditJsonContext.Default.BranchAuditDraftsResponse)
            ?? throw new InvalidDataException("Issue batch drafting returned no payload.");

        if (parsed.Drafts is not { Count: > 0, })
        {
            throw new InvalidDataException("Issue batch drafting returned zero drafts.");
        }

        var drafts = new List<ParsedBranchAuditDraft>(parsed.Drafts.Count);
        foreach (var raw in parsed.Drafts)
        {
            if (raw is null || string.IsNullOrWhiteSpace(raw.Key)
                || string.IsNullOrWhiteSpace(raw.Title) || string.IsNullOrWhiteSpace(raw.Body))
            {
                throw new InvalidDataException("An Issue draft returned an empty key, title, or body.");
            }

            if (ContainsReservedMarker(raw.Title) || ContainsReservedMarker(raw.Body))
            {
                throw new InvalidDataException("An Issue draft returned a reserved operation marker.");
            }

            drafts.Add(new(
                raw.Key.Trim().ToUpperInvariant(),
                raw.Title.Trim(),
                raw.Body.Trim(),
                raw.ExistingIssueNumber));
        }

        return drafts;
    }

    public static string FormatPlanMarkdown(BranchAuditPlan plan, ResolvedOutputLanguage? outputLanguage = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var isChinese = outputLanguage?.CultureTag.StartsWith("zh", StringComparison.OrdinalIgnoreCase) == true;
        var shortSha = plan.Revision.Length > 7 ? plan.Revision[..7] : plan.Revision;
        var shaSuffix = string.IsNullOrWhiteSpace(shortSha) ? "" : $" (`{shortSha}`)";

        var builder = new StringBuilder();
        builder.AppendLine(
                isChinese
                    ? $"### 分支技术体检：`{plan.Branch}`{shaSuffix}"
                    : $"### Branch Technical Audit: `{plan.Branch}`{shaSuffix}")
            .AppendLine()
            .AppendLine(plan.Summary);

        if (plan.Candidates.Count == 0)
        {
            return builder
                .AppendLine()
                .AppendLine(isChinese
                    ? "当前分支未发现需要立项的高价值架构、矛盾或结构性问题。"
                    : "No high-leverage architectural, contradiction, or structural issues were identified on this branch.")
                .ToString()
                .TrimEnd();
        }

        builder.AppendLine();
        foreach (var candidate in plan.Candidates)
        {
            var duplicateTag = "";
            if (candidate.ExistingIssueNumber is { } existing)
            {
                duplicateTag = isChinese ? $" · 已有 #{existing}" : $" · Existing #{existing}";
            }

            var evidenceText = string.Join(isChinese ? "；" : "; ", candidate.Evidence.Select(item => $"`{item}`"));
            var headerLine = string.Create(
                CultureInfo.InvariantCulture,
                $"- **{candidate.Key} [{candidate.Category} · {candidate.Severity}{duplicateTag}] {candidate.Title}**");
            var problemLine = string.Create(CultureInfo.InvariantCulture, $"  - {candidate.Problem}");
            var evidenceLine = isChinese
                ? string.Create(CultureInfo.InvariantCulture, $"  - 证据: {evidenceText}")
                : string.Create(CultureInfo.InvariantCulture, $"  - Evidence: {evidenceText}");
            var scopeLine = isChinese
                ? string.Create(CultureInfo.InvariantCulture, $"  - 建议范围: {candidate.ProposedScope}")
                : string.Create(CultureInfo.InvariantCulture, $"  - Proposed scope: {candidate.ProposedScope}");
            builder.AppendLine(headerLine)
                .AppendLine(problemLine)
                .AppendLine(evidenceLine)
                .AppendLine(scopeLine);
        }

        return builder.ToString().TrimEnd();
    }

    public static IReadOnlyList<ChatQuestion>? BuildSelectionQuestion(
        BranchAuditPlan plan,
        string? followUpPrompt = null,
        ResolvedOutputLanguage? outputLanguage = null,
        IReadOnlyList<ChatQuestion>? clarifyingQuestions = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Candidates.Count == 0)
        {
            return null;
        }

        var isChinese = outputLanguage?.CultureTag.StartsWith("zh", StringComparison.OrdinalIgnoreCase) == true;
        var defaultPrompt = isChinese
            ? "勾选要生成待确认 Issue 的条目（也可直接在下方输入调整或合并要求）："
            : "Select candidates to draft as pending Issue proposals (or reply below to refine/merge):";
        var prompt = string.IsNullOrWhiteSpace(followUpPrompt) ? defaultPrompt : followUpPrompt.Trim();

        var options = plan.Candidates
            .Take(MAX_CANDIDATES)
            .Select(candidate =>
            {
                var duplicateNote = "";
                if (candidate.ExistingIssueNumber is { } existing)
                {
                    duplicateNote = isChinese ? $"（可能与 #{existing} 重叠）" : $" (overlaps #{existing})";
                }

                return new ChatQuestionOption(
                    $"{candidate.Key}: {candidate.Title}",
                    $"[{candidate.Category} · {candidate.Severity}]{duplicateNote} {candidate.Problem}",
                    candidate.Recommended);
            })
            .ToArray();

        var result = new List<ChatQuestion>(4);
        result.Add(new("audit_plan_select", prompt, options, AllowMultiple: true, AllowCustomAnswer: true));
        if (clarifyingQuestions is { Count: > 0, })
        {
            foreach (var question in clarifyingQuestions)
            {
                if (result.Count >= 4)
                {
                    break;
                }

                if (!string.Equals(question.Id, "audit_plan_select", StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(question);
                }
            }
        }

        return result;
    }

    private static bool ContainsReservedMarker(string text)
    {
        return text.Contains("devagents:goal:", StringComparison.OrdinalIgnoreCase)
            || text.Contains("devagents:operation:", StringComparison.OrdinalIgnoreCase);
    }

    private static string UnwrapJsonFence(string text)
    {
        if (!text.StartsWith("```", StringComparison.Ordinal))
        {
            return text;
        }

        var firstNewLine = text.IndexOf('\n', StringComparison.Ordinal);
        var lastFence = text.LastIndexOf("```", StringComparison.Ordinal);
        if (firstNewLine < 0 || lastFence <= firstNewLine)
        {
            return text;
        }

        return text[(firstNewLine + 1)..lastFence].Trim();
    }
}