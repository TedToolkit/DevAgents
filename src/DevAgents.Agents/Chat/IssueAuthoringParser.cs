// -----------------------------------------------------------------------
// <copyright file="IssueAuthoringParser.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

namespace DevAgents.Agents.Chat;

public static class IssueAuthoringParser
{
    public static ParsedIssueAuthoringTurn ParseInteractiveTurn(string rawResponse)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawResponse);
        var candidateJson = UnwrapJsonFence(rawResponse.Trim());
        var parsed = JsonSerializer.Deserialize(candidateJson, IssueAuthoringJsonContext.Default.IssueAuthoringTurnResponse);
        if (parsed is not null && !string.IsNullOrWhiteSpace(parsed.Action))
        {
            var action = parsed.Action.Trim();
            if (string.Equals(action, "clarify", StringComparison.OrdinalIgnoreCase))
            {
                var reply = string.IsNullOrWhiteSpace(parsed.Reply)
                    ? throw new InvalidDataException("Issue clarification returned an empty reply.")
                    : parsed.Reply.Trim();
                var questions = ChatReplyParser.NormalizeQuestions(parsed.Questions);
                if (questions.Count == 0)
                {
                    throw new InvalidDataException("Issue clarification must include at least one structured question.");
                }

                return new(true, reply, questions, null);
            }

            if (string.Equals(action, "draft_issue", StringComparison.OrdinalIgnoreCase))
            {
                if (parsed.Draft is null)
                {
                    throw new InvalidDataException("Issue authoring returned no draft payload.");
                }

                var draft = ValidateDraft(
                    "I1",
                    parsed.Draft.Title,
                    parsed.Draft.Body,
                    parsed.Draft.ExistingIssueNumber,
                    parsed.Draft.Labels,
                    parsed.Draft.Milestone);
                var reply = string.IsNullOrWhiteSpace(parsed.Reply)
                    ? "The Issue draft is ready for owner review."
                    : parsed.Reply.Trim();
                return new(false, reply, null, draft);
            }

            throw new InvalidDataException($"Unsupported Issue authoring action '{parsed.Action}'.");
        }

        // Backward-compatible fallback for flat { title, body, existingIssueNumber } payloads.
        var legacy = JsonSerializer.Deserialize(
            candidateJson,
            IssueAuthoringJsonContext.Default.LegacyIssueAuthorProposalResponse);
        if (legacy is not null
            && (legacy.ExistingIssueNumber is not null
                || !string.IsNullOrWhiteSpace(legacy.Title)
                || !string.IsNullOrWhiteSpace(legacy.Body)))
        {
            var draft = ValidateDraft("I1", legacy.Title, legacy.Body, legacy.ExistingIssueNumber);
            return new(false, "The Issue draft is ready for owner review.", null, draft);
        }

        throw new InvalidDataException("The Issue author returned no valid proposal.");
    }

    public static IReadOnlyList<ParsedIssueDraft> ParseBatchDrafts(string rawResponse)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawResponse);
        var candidateJson = UnwrapJsonFence(rawResponse.Trim());
        var parsed = JsonSerializer.Deserialize(candidateJson, IssueAuthoringJsonContext.Default.IssueAuthoringBatchDraftsResponse)
            ?? throw new InvalidDataException("Issue batch drafting returned no payload.");

        if (parsed.Drafts is not { Count: > 0, })
        {
            throw new InvalidDataException("Issue batch drafting returned zero drafts.");
        }

        var drafts = new List<ParsedIssueDraft>(parsed.Drafts.Count);
        foreach (var raw in parsed.Drafts)
        {
            if (raw is null || string.IsNullOrWhiteSpace(raw.Key))
            {
                throw new InvalidDataException("An Issue draft returned an empty key.");
            }

            var draft = ValidateDraft(
                raw.Key.Trim().ToUpperInvariant(),
                raw.Title,
                raw.Body,
                raw.ExistingIssueNumber,
                raw.Labels,
                raw.Milestone);
            drafts.Add(draft);
        }

        return drafts;
    }

    private static ParsedIssueDraft ValidateDraft(
        string key,
        string? rawTitle,
        string? rawBody,
        int? existingIssueNumber,
        IReadOnlyList<string>? rawLabels = null,
        string? rawMilestone = null)
    {
        var title = rawTitle?.Trim() ?? "";
        var body = rawBody?.Trim() ?? "";
        if (existingIssueNumber is null && (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(body)))
        {
            throw new InvalidDataException("The Issue author returned an empty title or body.");
        }

        if (ContainsReservedMarker(title) || ContainsReservedMarker(body))
        {
            throw new InvalidDataException("The Issue author returned a reserved operation marker.");
        }

        var milestone = string.IsNullOrWhiteSpace(rawMilestone) ? null : rawMilestone.Trim();
        if (milestone is not null && ContainsReservedMarker(milestone))
        {
            throw new InvalidDataException("The Issue author returned a reserved operation marker.");
        }

        var labels = NormalizeLabels(rawLabels);
        return new(key, title, body, existingIssueNumber, labels, milestone);
    }

    private static string[]? NormalizeLabels(IReadOnlyList<string>? rawLabels)
    {
        if (rawLabels is not { Count: > 0, })
        {
            return null;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(5);
        foreach (var raw in rawLabels)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var trimmed = raw.Trim();
            if (ContainsReservedMarker(trimmed))
            {
                throw new InvalidDataException("The Issue author returned a reserved operation marker.");
            }

            if (seen.Add(trimmed))
            {
                result.Add(trimmed);
                if (result.Count >= 5)
                {
                    break;
                }
            }
        }

        return result.Count > 0 ? [.. result,] : null;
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