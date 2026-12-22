// -----------------------------------------------------------------------
// <copyright file="IssueQuery.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal static class IssueQuery
{
    private static readonly string[] _qualifiers = ["is", "state", "author", "label", "milestone", "assignee", "type", "no", "sort",];

    private static readonly IssueQueryOption[] _commonOptions =
    [
        new("is", "issue"), new("is", "open"), new("state", "open"),
        new("author", "@me"), new("assignee", "@me"), new("assignee", "*"), new("no", "assignee"), new("no", "label"),
        new("no", "milestone"), new("no", "type"), new("sort", "created-desc"), new("sort", "created-asc"),
        new("sort", "updated-desc"), new("sort", "updated-asc"),
    ];

    public static IEnumerable<IssueQueryToken> Tokenize(string query)
    {
        var start = -1;
        var quoted = false;
        for (var index = 0; index < query.Length; index++)
        {
            var character = query[index];
            if (!quoted && char.IsWhiteSpace(character))
            {
                if (start >= 0)
                {
                    yield return new(query[start..index], start);
                    start = -1;
                }

                continue;
            }

            if (start < 0)
            {
                start = index;
            }

            if (character == '"')
            {
                quoted = !quoted;
            }
        }

        if (start < 0)
        {
            yield break;
        }

        yield return new(query[start..], start);
    }

    public static bool IsQualifier(string qualifier)
    {
        return _qualifiers.Contains(qualifier.TrimStart('-'), StringComparer.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<IssueQueryOption> Options(IssueObservation? observation)
    {
        var issues = observation?.Issues.Select(item => item.Issue).Where(issue => issue.IsOpen).ToArray() ?? Array.Empty<NativeIssue>();
        var choices = observation?.Choices;
        var options = new List<IssueQueryOption>(_commonOptions);
        options.AddRange(issues.Select(issue => issue.Author?.Login).OfType<string>()
            .Select(value => new IssueQueryOption("author", value)));
        options.AddRange((choices?.Assignees ?? []).Concat(issues.SelectMany(issue => issue.Assignees))
            .Select(account => new IssueQueryOption("assignee", account.Login)));
        options.AddRange((choices?.Labels ?? []).Concat(issues.SelectMany(issue => issue.Labels))
            .Select(label => new IssueQueryOption("label", label.Name, label.Color)));
        options.AddRange((choices?.Milestones ?? []).Concat(issues.Select(issue => issue.Milestone).OfType<NativeMilestone>())
            .Select(milestone => new IssueQueryOption("milestone", milestone.Title)));
        options.AddRange(issues.Select(issue => issue.IssueType).OfType<string>().Where(value => value.Length > 0)
            .Select(value => new IssueQueryOption("type", value)));
        return options.DistinctBy(option => option.Term, StringComparer.OrdinalIgnoreCase)
            .OrderBy(option => option.Value, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static IReadOnlyList<IssueQuerySuggestion> Suggest(string query, int caret, IReadOnlyList<IssueQueryOption> options)
    {
        caret = Math.Clamp(caret, 0, query.Length);
        var token = Tokenize(query).FirstOrDefault(item => item.Start <= caret && item.Start + item.Raw.Length >= caret)
            ?? new("", caret);
        var negation = token.Raw.StartsWith('-', StringComparison.Ordinal) ? "-" : "";
        var text = token.Text.TrimStart('-');
        var separator = text.IndexOf(':', StringComparison.Ordinal);
        IEnumerable<IssueQueryOption> candidates;
        if (separator < 0)
        {
            candidates = _qualifiers.Where(qualifier => qualifier.StartsWith(text, StringComparison.OrdinalIgnoreCase))
                .Select(qualifier => new IssueQueryOption(negation + qualifier, ""));
        }
        else
        {
            var qualifier = text[..separator];
            var value = text[(separator + 1)..];
            candidates = options.Where(option => string.Equals(option.Qualifier, qualifier, StringComparison.OrdinalIgnoreCase)
                    && option.Value.Contains(value, StringComparison.OrdinalIgnoreCase))
                .Select(option => option with { Qualifier = negation + option.Qualifier, });
        }

        return candidates.Take(20).Select(option =>
        {
            var end = token.Start + token.Raw.Length;
            var suffix = query[end..];
            var space = option.Value.Length > 0 && (suffix.Length == 0 || !char.IsWhiteSpace(suffix[0])) ? " " : "";
            return new IssueQuerySuggestion(option, query[..token.Start] + option.Term + space + suffix,
                token.Start + option.Term.Length + space.Length);
        }).ToArray();
    }

    public static IReadOnlyList<IssueQueryChip> Chips(string query, IReadOnlyList<IssueQueryOption> options)
    {
        return Tokenize(query).Where(token => IsQualifier(token.Qualifier) && token.Value.Length > 0)
            .Select(token => new IssueQueryChip(token, options.FirstOrDefault(option =>
                string.Equals(option.Qualifier, token.Qualifier.TrimStart('-'), StringComparison.OrdinalIgnoreCase)
                && string.Equals(option.Value, token.Value, StringComparison.OrdinalIgnoreCase))?.Color)).ToArray();
    }

    public static string Toggle(string query, IssueQueryOption option)
    {
        var tokens = Tokenize(query).ToArray();
        var matching = tokens.FirstOrDefault(token =>
            string.Equals(token.Text, option.Prefix + option.Value, StringComparison.OrdinalIgnoreCase));
        if (matching is not null)
        {
            return Remove(query, matching);
        }

        var singleValue = option.Qualifier is "author" or "milestone" or "type";
        query = string.Join(' ', tokens.Where(token =>
            !string.Equals(token.Qualifier, option.Qualifier, StringComparison.OrdinalIgnoreCase)
            || (!singleValue && token.Value.Length > 0)).Select(token => token.Raw));

        return query.Length == 0 ? option.Term + " " : query.TrimEnd() + " " + option.Term + " ";
    }

    public static string Remove(string query, IssueQueryToken token)
    {
        if (token.Start + token.Raw.Length > query.Length || !query.AsSpan(token.Start, token.Raw.Length).SequenceEqual(token.Raw))
        {
            return query;
        }

        return (query[..token.Start].TrimEnd() + " " + query[(token.Start + token.Raw.Length)..].TrimStart()).Trim();
    }
}