// -----------------------------------------------------------------------
// <copyright file="IssueQuery.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal static class IssueQuery
{
    public const string DEFAULT_QUERY = WorkspaceScopeOverrides.DEFAULT_ISSUE_QUERY;

    private static readonly string[] _qualifiers =
        ["author", "label", "milestone", "assignee", "type", "no", "sort", "priority", "effort", "created", "updated", "project",];

    private static readonly IssueQueryOption[] _commonOptions =
    [
        new("author", "@me"), new("assignee", "@me"), new("sort", "created-desc"), new("sort", "created-asc"),
        new("sort", "updated-desc"), new("sort", "updated-asc"),
    ];

    private static readonly string[] _presenceQualifiers = ["author", "assignee", "label", "milestone", "type",];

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
                    var token = new IssueQueryToken(query[start..index], start);
                    if (ContinuesDateFilter(query, index, token))
                    {
                        continue;
                    }

                    yield return token;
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

    private static bool ContinuesDateFilter(string query, int index, IssueQueryToken token)
    {
        if (!IsTimeQualifier(token.Qualifier) || token.Value is not ("" or ">" or ">=" or "<" or "<=" or "="))
        {
            return false;
        }

        while (index < query.Length && char.IsWhiteSpace(query[index]))
        {
            index++;
        }

        return index == query.Length || char.IsAsciiDigit(query[index]) || query[index] is '>' or '<' or '=';
    }

    public static bool IsQualifier(string qualifier)
    {
        return _qualifiers.Contains(qualifier.TrimStart('-'), StringComparer.OrdinalIgnoreCase) || IsFieldQualifier(qualifier);
    }

    public static bool IsTimeQualifier(string qualifier)
    {
        var value = qualifier.TrimStart('-');
        return value.Equals("created", StringComparison.OrdinalIgnoreCase)
            || value.Equals("updated", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsFieldQualifier(string qualifier)
    {
        return GetFieldName(qualifier) is not null;
    }

    public static bool SupportsPresence(string qualifier)
    {
        return _presenceQualifiers.Contains(qualifier.TrimStart('-'), StringComparer.OrdinalIgnoreCase) || IsFieldQualifier(qualifier);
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
        foreach (var qualifier in _presenceQualifiers)
        {
            AddPresenceOptions(options, qualifier);
        }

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
        var fields = issues.SelectMany(issue => issue.Fields ?? []).ToArray();
        options.AddRange(fields.Where(field => !string.IsNullOrWhiteSpace(field.Value))
            .Select(field => new IssueQueryOption(FieldQualifier(field.Name), field.Value, field.Color)));
        foreach (var qualifier in fields.Select(field => FieldQualifier(field.Name)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            AddPresenceOptions(options, qualifier);
        }

        AddDateOptions(options, "created", issues.Select(issue => issue.CreatedAt).OfType<DateTimeOffset>());
        AddDateOptions(options, "updated", issues.Select(issue => issue.UpdatedAt));
        return options.DistinctBy(option => option.Term, StringComparer.OrdinalIgnoreCase)
            .OrderBy(option => option.Value, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static void AddPresenceOptions(List<IssueQueryOption> options, string qualifier)
    {
        options.Add(new(qualifier, "*", DisplayOverride: Localization.Issues.AnyValue, IsAny: true));
        options.Add(new("no", qualifier, DisplayOverride: Localization.Issues.NoneValue));
    }

    private static void AddDateOptions(List<IssueQueryOption> options, string qualifier, IEnumerable<DateTimeOffset> timestamps)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var dates = timestamps.Select(time => DateOnly.FromDateTime(time.LocalDateTime)).Distinct();
        options.AddRange(dates.Select(date => new IssueQueryOption(qualifier, IssueDateFilter.Format(date))));
        options.Add(new(qualifier, ">=" + IssueDateFilter.Format(today.AddDays(-6))));
        options.Add(new(qualifier, ">=" + IssueDateFilter.Format(today.AddDays(-29))));
    }

    public static IReadOnlyList<IssueQuerySuggestion> Suggest(string query, int caret, IReadOnlyList<IssueQueryOption> options)
    {
        caret = Math.Clamp(caret, 0, query.Length);
        var token = Tokenize(query).FirstOrDefault(item => item.Start <= caret && item.Start + item.Raw.Length >= caret);
        if (token is null && caret > 0 && char.IsWhiteSpace(query[caret - 1]))
        {
            return [];
        }

        token ??= new("", caret);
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
                    && (option.Value.Contains(value, StringComparison.OrdinalIgnoreCase)
                        || option.DisplayValue.Contains(value, StringComparison.OrdinalIgnoreCase)
                        || option.FullName?.Contains(value, StringComparison.OrdinalIgnoreCase) == true))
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
            .Select(token =>
            {
                var option = options.FirstOrDefault(item => MatchesOption(token, item));
                return new IssueQueryChip(token, option?.Color, option?.SuggestionValue, option?.FullName);
            }).ToArray();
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
            && (!IsTimeQualifier(token.Qualifier) || IssueDateFilter.TryParse(token.Value, out _))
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
        var matching = tokens.FirstOrDefault(token => MatchesOption(token, option)
            && token.Qualifier.StartsWith('-', StringComparison.Ordinal) == option.Qualifier.StartsWith('-', StringComparison.Ordinal));
        if (matching is not null)
        {
            return Remove(query, matching);
        }

        return Set(query, option);
    }

    private static bool MatchesOption(IssueQueryToken token, IssueQueryOption option)
    {
        if (!SameQualifier(token.Qualifier, option.Qualifier))
        {
            return false;
        }

        if (IsFieldQualifier(option.Qualifier))
        {
            var values = token.FieldValues();
            return values.Count == 1 && string.Equals(values[0].Value, option.Value, StringComparison.OrdinalIgnoreCase)
                && (option.Value != "*" || option.IsAny != values[0].Quoted);
        }

        if (option.Qualifier == "no" && SupportsPresence(option.Value))
        {
            return SameQualifier(token.Value, option.Value);
        }

        return string.Equals(token.Value, option.Value, StringComparison.OrdinalIgnoreCase)
            && (option.Value != "*" || option.IsAny == token.IsAnyValue);
    }

    public static string Set(string query, IssueQueryOption option)
    {
        var tokens = Tokenize(query);
        var target = option.Qualifier == "no" ? option.Value : option.Qualifier;
        var supportsPresence = SupportsPresence(target);
        var presence = option.IsAny || option.Qualifier == "no";
        var singleValue = option.Qualifier is "author" or "milestone" or "type" or "project" || IsTimeQualifier(option.Qualifier)
            || IsFieldQualifier(option.Qualifier);
        query = string.Join(' ', tokens.Where(token =>
        {
            if (supportsPresence && token.Qualifier.TrimStart('-').Equals("no", StringComparison.OrdinalIgnoreCase)
                && SameQualifier(token.Value, target))
            {
                return false;
            }

            if (supportsPresence && SameQualifier(token.Qualifier, target) && (presence || token.IsAnyValue))
            {
                return false;
            }

            return !SameQualifier(token.Qualifier, option.Qualifier) || (!singleValue && token.Value.Length > 0);
        }).Select(token => token.Raw));

        return query.Length == 0 ? option.Term + " " : query.TrimEnd() + " " + option.Term + " ";
    }

    public static string RemoveDuplicateFilters(string query, bool commitTrailing)
    {
        var seen = new HashSet<(string Qualifier, string Value)>();
        return RemoveTerms(query, Tokenize(query).Where(token => IsQualifier(token.Qualifier)
            && IsComplete(token, query, commitTrailing) && !seen.Add(FilterIdentity(token))));
    }

    private static (string Qualifier, string Value) FilterIdentity(IssueQueryToken token)
    {
        var qualifier = NormalizeQualifier(token.Qualifier);
        if (token.Qualifier.StartsWith('-', StringComparison.Ordinal))
        {
            qualifier = "-" + qualifier;
        }

        var value = token.Value;
        if (IsFieldQualifier(token.Qualifier))
        {
            value = string.Join(',', token.FieldValues().Select(item =>
                    item.Value == "*" && !item.Quoted ? "*" : IssueQueryToken.Quote(item.Value, true))
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase));
        }
        else if (IsTimeQualifier(token.Qualifier) && IssueDateFilter.TryParse(value, out var date))
        {
            value = date.Query;
        }
        else if (qualifier.Equals("no", StringComparison.OrdinalIgnoreCase) && GetFieldName(value) is { } field)
        {
            value = FieldQualifier(field);
        }
        else if (SupportsPresence(qualifier) && value == "*" && !token.IsAnyValue)
        {
            value = "\"*\"";
        }

        return (qualifier.ToUpperInvariant(), value.ToUpperInvariant());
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