// -----------------------------------------------------------------------
// <copyright file="StructuredQueryEngine.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text;

namespace DevAgents.Desktop.Services;

internal sealed class StructuredQueryEngine
{
    private readonly string[] _qualifiers;

    private readonly string[] _presenceQualifiers;

    private readonly string[] _singleValueQualifiers;

    private readonly string[] _obsoleteQualifiers;

    private readonly bool _supportsFieldQualifiers;

    public StructuredQueryEngine(
        string[] qualifiers,
        string[] presenceQualifiers,
        string[] singleValueQualifiers,
        string[] obsoleteQualifiers,
        bool supportsFieldQualifiers)
    {
        _qualifiers = qualifiers;
        _presenceQualifiers = presenceQualifiers;
        _singleValueQualifiers = singleValueQualifiers;
        _obsoleteQualifiers = obsoleteQualifiers;
        _supportsFieldQualifiers = supportsFieldQualifiers;
    }

    public static IEnumerable<QueryToken> Tokenize(string query)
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
                    var token = new QueryToken(query[start..index], start);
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

            if (quoted && QueryToken.IsEscape(query, index))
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

    public bool IsQualifier(string qualifier)
    {
        return _qualifiers.Contains(qualifier.TrimStart('-'), StringComparer.OrdinalIgnoreCase)
            || (_supportsFieldQualifiers && IsFieldQualifier(qualifier));
    }

    public static bool IsTimeQualifier(string qualifier)
    {
        var value = qualifier.TrimStart('-');
        return value.Equals("created", StringComparison.OrdinalIgnoreCase)
            || value.Equals("updated", StringComparison.OrdinalIgnoreCase);
    }

    public bool IsFieldQualifier(string qualifier)
    {
        return _supportsFieldQualifiers && GetFieldName(qualifier) is not null;
    }

    public bool SupportsPresence(string qualifier)
    {
        return _presenceQualifiers.Contains(qualifier.TrimStart('-'), StringComparer.OrdinalIgnoreCase)
            || IsFieldQualifier(qualifier);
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

    public void AddStandardOptions(List<QueryOption> options)
    {
        options.Add(new("sort", "created-desc"));
        options.Add(new("sort", "created-asc"));
        options.Add(new("sort", "updated-desc"));
        options.Add(new("sort", "updated-asc"));
        foreach (var qualifier in _presenceQualifiers)
        {
            AddPresenceOptions(options, qualifier);
        }
    }

    public static IReadOnlyList<QueryOption> OrderOptions(IEnumerable<QueryOption> options)
    {
        return options.DistinctBy(option => option.Term, StringComparer.OrdinalIgnoreCase)
            .OrderBy(option => option.Value, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static void AddPresenceOptions(List<QueryOption> options, string qualifier)
    {
        options.Add(new(qualifier, "*", DisplayOverride: Localization.Issues.AnyValue, IsAny: true));
        options.Add(new("no", qualifier, DisplayOverride: Localization.Issues.NoneValue));
    }

    public static void AddDateOptions(List<QueryOption> options, string qualifier, IEnumerable<DateTimeOffset> timestamps)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var dates = timestamps.Select(time => DateOnly.FromDateTime(time.LocalDateTime)).Distinct();
        options.AddRange(dates.Select(date => new QueryOption(qualifier, QueryDateFilter.Format(date))));
        options.Add(new(qualifier, ">=" + QueryDateFilter.Format(today.AddDays(-6))));
        options.Add(new(qualifier, ">=" + QueryDateFilter.Format(today.AddDays(-29))));
    }

    public IReadOnlyList<QuerySuggestion> Suggest(string query, int caret, IReadOnlyList<QueryOption> options)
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
        IEnumerable<QueryOption> candidates;
        if (token.Qualifier.Length == 0)
        {
            candidates = _qualifiers.Concat(options.Select(option => option.Qualifier))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(qualifier => qualifier.StartsWith(text, StringComparison.OrdinalIgnoreCase))
                .Select(qualifier => new QueryOption(negation + qualifier, ""));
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
            return new QuerySuggestion(option, query[..token.Start] + option.Term + space + suffix,
                token.Start + option.Term.Length + space.Length);
        }).ToArray();
    }

    public IReadOnlyList<QueryChip> Chips(string query, IReadOnlyList<QueryOption> options, bool commitTrailing = true)
    {
        return Tokenize(query).Where(token => IsQualifier(token.Qualifier) && IsComplete(token, query, commitTrailing))
            .Select(token =>
            {
                var option = options.FirstOrDefault(item => MatchesOption(token, item));
                return new QueryChip(token, option?.Color, option?.SuggestionValue, option?.FullName);
            }).ToArray();
    }

    public IReadOnlyList<QueryChip> RefreshChips(string query, IReadOnlyList<QueryOption> options,
        IReadOnlyList<QueryChip> activeChips)
    {
        var activeTokens = activeChips.Select(chip => chip.Token).ToHashSet();
        return Chips(query, options).Where(chip => activeTokens.Contains(chip.Token)).ToArray();
    }

    public string Normalize(string query, bool commitTrailing)
    {
        return RemoveDuplicateFilters(RemoveObsoleteTerms(query, commitTrailing), commitTrailing);
    }

    public bool IsObsoleteQualifier(string qualifier)
    {
        return _obsoleteQualifiers.Contains(qualifier.TrimStart('-'), StringComparer.OrdinalIgnoreCase);
    }

    public string RemoveObsoleteTerms(string query, bool commitTrailing)
    {
        return RemoveTerms(query, Tokenize(query).Where(token => IsObsoleteQualifier(token.Qualifier)
            && IsComplete(token, query, commitTrailing)));
    }

    public static string Compose(IEnumerable<QueryChip> chips, string text)
    {
        var prefix = string.Join(' ', chips.Select(chip => chip.Token.Raw));
        return prefix.Length == 0 ? text : prefix + " " + text;
    }

    public static string Draft(string query, IReadOnlyList<QueryChip> chips)
    {
        return RemoveTerms(query, chips.Select(chip => chip.Token));
    }

    public string Toggle(string query, QueryOption option)
    {
        var tokens = Tokenize(query).ToArray();
        var matching = tokens.FirstOrDefault(token => MatchesOption(token, option)
            && token.Qualifier.StartsWith('-', StringComparison.Ordinal) == option.Qualifier.StartsWith('-', StringComparison.Ordinal));
        return matching is not null ? Remove(query, matching) : Set(query, option);
    }

    public string Set(string query, QueryOption option)
    {
        var tokens = Tokenize(query);
        var target = option.Qualifier == "no" ? option.Value : option.Qualifier;
        var supportsPresence = SupportsPresence(target);
        var presence = option.IsAny || option.Qualifier == "no";
        var singleValue = _singleValueQualifiers.Contains(option.Qualifier, StringComparer.OrdinalIgnoreCase)
            || IsTimeQualifier(option.Qualifier) || IsFieldQualifier(option.Qualifier);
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

    public string RemoveDuplicateFilters(string query, bool commitTrailing)
    {
        var seen = new HashSet<(string Qualifier, string Value)>();
        return RemoveTerms(query, Tokenize(query).Where(token => IsQualifier(token.Qualifier)
            && IsComplete(token, query, commitTrailing) && !seen.Add(FilterIdentity(token))));
    }

    public static string Remove(string query, QueryToken token)
    {
        if (token.Start + token.Raw.Length > query.Length || !query.AsSpan(token.Start, token.Raw.Length).SequenceEqual(token.Raw))
        {
            return query;
        }

        return (query[..token.Start].TrimEnd() + " " + query[(token.Start + token.Raw.Length)..].TrimStart()).Trim();
    }

    private string NormalizeQualifier(string qualifier)
    {
        return _supportsFieldQualifiers && GetFieldName(qualifier) is { } field
            ? FieldQualifier(field)
            : qualifier.TrimStart('-');
    }

    private bool SameQualifier(string left, string right)
    {
        return string.Equals(NormalizeQualifier(left), NormalizeQualifier(right), StringComparison.OrdinalIgnoreCase);
    }

    private static bool ContinuesDateFilter(string query, int index, QueryToken token)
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

    private static bool IsComplete(QueryToken token, string query, bool commitTrailing)
    {
        return token.Value.Length > 0 && token.HasClosedQuotes
            && (!IsTimeQualifier(token.Qualifier) || QueryDateFilter.TryParse(token.Value, out _))
            && (commitTrailing || token.Start + token.Raw.Length < query.Length);
    }

    private static string RemoveTerms(string query, IEnumerable<QueryToken> terms)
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

    private bool MatchesOption(QueryToken token, QueryOption option)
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

    private (string Qualifier, string Value) FilterIdentity(QueryToken token)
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
                    item.Value == "*" && !item.Quoted ? "*" : QueryToken.Quote(item.Value, true))
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase));
        }
        else if (IsTimeQualifier(token.Qualifier) && QueryDateFilter.TryParse(value, out var date))
        {
            value = date.Query;
        }
        else if (_supportsFieldQualifiers && qualifier.Equals("no", StringComparison.OrdinalIgnoreCase)
            && GetFieldName(value) is { } field)
        {
            value = FieldQualifier(field);
        }
        else if (SupportsPresence(qualifier) && value == "*" && !token.IsAnyValue)
        {
            value = "\"*\"";
        }

        return (qualifier.ToUpperInvariant(), value.ToUpperInvariant());
    }
}