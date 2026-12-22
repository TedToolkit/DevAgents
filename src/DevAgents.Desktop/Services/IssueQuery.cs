// -----------------------------------------------------------------------
// <copyright file="IssueQuery.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal static class IssueQuery
{
    private static readonly string[] _qualifiers =
        ["author", "label", "milestone", "assignee", "type", "no", "sort", "priority", "effort", "created", "updated",];

    private static readonly IssueQueryOption[] _commonOptions =
    [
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

            if (quoted && IssueQueryToken.IsEscape(query, index))
            {
                index++;
            }
            else if (character == '"')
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
        return _qualifiers.Contains(qualifier.TrimStart('-'), StringComparer.OrdinalIgnoreCase) || IsFieldQualifier(qualifier);
    }

    public static bool IsFieldQualifier(string qualifier)
    {
        return GetFieldName(qualifier) is not null;
    }

    public static string? GetFieldName(string qualifier)
    {
        var name = qualifier.TrimStart('-');
        if (name.Equals("priority", StringComparison.OrdinalIgnoreCase) || name.Equals("effort", StringComparison.OrdinalIgnoreCase))
        {
            return name;
        }

        return name.StartsWith("field.", StringComparison.OrdinalIgnoreCase) && name.Length > 6 ? name[6..] : null;
    }

    public static string FieldQualifier(string name)
    {
        return "field." + name;
    }

    private static string NormalizeQualifier(string qualifier)
    {
        return GetFieldName(qualifier) is { } field ? FieldQualifier(field) : qualifier.TrimStart('-');
    }

    private static bool SameQualifier(string left, string right)
    {
        return string.Equals(NormalizeQualifier(left), NormalizeQualifier(right), StringComparison.OrdinalIgnoreCase);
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
        options.AddRange(issues.Where(issue => !string.IsNullOrEmpty(issue.IssueType))
            .Select(issue => new IssueQueryOption("type", issue.IssueType!, IssueLabelBrushConverter.TypeColor(issue))));
        var fields = issues.SelectMany(issue => issue.Fields).ToArray();
        options.AddRange(fields.Select(field => new IssueQueryOption(FieldQualifier(field.Name), field.Value, field.Color)));
        options.AddRange(fields.Select(field => new IssueQueryOption("no", FieldQualifier(field.Name))));
        AddDateOptions(options, "created", issues.Select(issue => issue.CreatedAt).OfType<DateTimeOffset>());
        AddDateOptions(options, "updated", issues.Select(issue => issue.UpdatedAt));
        return options.DistinctBy(option => option.Term, StringComparer.OrdinalIgnoreCase)
            .OrderBy(option => option.Value, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static void AddDateOptions(List<IssueQueryOption> options, string qualifier, IEnumerable<DateTimeOffset> timestamps)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var dates = timestamps.Select(time => DateOnly.FromDateTime(time.LocalDateTime)).Distinct();
        options.AddRange(dates.Select(date => new IssueQueryOption(qualifier, FormatDate(date))));
        options.Add(new(qualifier, ">=" + FormatDate(today.AddDays(-6))));
        options.Add(new(qualifier, ">=" + FormatDate(today.AddDays(-29))));
    }

    private static string FormatDate(in DateOnly date)
    {
        return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public static IReadOnlyList<IssueQuerySuggestion> Suggest(string query, int caret, IReadOnlyList<IssueQueryOption> options)
    {
        caret = Math.Clamp(caret, 0, query.Length);
        var token = Tokenize(query).FirstOrDefault(item => item.Start <= caret && item.Start + item.Raw.Length >= caret)
            ?? new("", caret);
        var negation = token.Raw.StartsWith('-', StringComparison.Ordinal) ? "-" : "";
        var text = token.Text.TrimStart('-');
        IEnumerable<IssueQueryOption> candidates;
        if (token.Qualifier.Length == 0)
        {
            candidates = _qualifiers.Concat(options.Select(option => option.Qualifier))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(qualifier => qualifier.StartsWith(text, StringComparison.OrdinalIgnoreCase))
                .Select(qualifier => new IssueQueryOption(negation + qualifier, ""));
        }
        else
        {
            var qualifier = token.Qualifier.TrimStart('-');
            var value = token.Value;
            candidates = options.Where(option => SameQualifier(option.Qualifier, qualifier)
                    && option.Value.Contains(value, StringComparison.OrdinalIgnoreCase))
                .Select(option => option with { Qualifier = negation + qualifier, });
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

    public static IReadOnlyList<IssueQueryChip> Chips(string query, IReadOnlyList<IssueQueryOption> options, bool commitTrailing = true)
    {
        return Tokenize(query).Where(token => IsQualifier(token.Qualifier) && IsComplete(token, query, commitTrailing))
            .Select(token => new IssueQueryChip(token, options.FirstOrDefault(option =>
                SameQualifier(option.Qualifier, token.Qualifier)
                && string.Equals(option.Value, token.Value, StringComparison.OrdinalIgnoreCase))?.Color)).ToArray();
    }

    public static bool IsObsoleteQualifier(string qualifier)
    {
        return qualifier.TrimStart('-').Equals("is", StringComparison.OrdinalIgnoreCase)
            || qualifier.TrimStart('-').Equals("state", StringComparison.OrdinalIgnoreCase);
    }

    public static string RemoveObsoleteTerms(string query, bool commitTrailing)
    {
        return RemoveTerms(query, Tokenize(query).Where(token => IsObsoleteQualifier(token.Qualifier)
            && IsComplete(token, query, commitTrailing)));
    }

    public static string Compose(IEnumerable<IssueQueryChip> chips, string text)
    {
        var prefix = string.Join(' ', chips.Select(chip => chip.Token.Raw));
        return prefix.Length == 0 ? text : prefix + " " + text;
    }

    public static string Draft(string query, IReadOnlyList<IssueQueryChip> chips)
    {
        return RemoveTerms(query, chips.Select(chip => chip.Token));
    }

    private static bool IsComplete(IssueQueryToken token, string query, bool commitTrailing)
    {
        return token.Value.Length > 0 && token.HasClosedQuotes
            && (commitTrailing || token.Start + token.Raw.Length < query.Length);
    }

    private static string RemoveTerms(string query, IEnumerable<IssueQueryToken> terms)
    {
        var builder = new StringBuilder();
        var start = 0;
        foreach (var token in terms)
        {
            builder.Append(query.AsSpan(start, token.Start - start));
            start = token.Start + token.Raw.Length;
            while (start < query.Length && char.IsWhiteSpace(query[start]))
            {
                start++;
            }
        }

        if (start == 0)
        {
            return query;
        }

        builder.Append(query.AsSpan(start));
        return builder.ToString().TrimStart();
    }

    public static string Toggle(string query, IssueQueryOption option)
    {
        var tokens = Tokenize(query).ToArray();
        var matching = tokens.FirstOrDefault(token =>
            SameQualifier(token.Qualifier, option.Qualifier)
            && token.Qualifier.StartsWith('-', StringComparison.Ordinal) == option.Qualifier.StartsWith('-', StringComparison.Ordinal)
            && string.Equals(token.Value, option.Value, StringComparison.OrdinalIgnoreCase));
        if (matching is not null)
        {
            return Remove(query, matching);
        }

        var singleValue = option.Qualifier is "author" or "milestone" or "type" or "created" or "updated"
            || IsFieldQualifier(option.Qualifier);
        query = string.Join(' ', tokens.Where(token =>
            !SameQualifier(token.Qualifier, option.Qualifier)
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