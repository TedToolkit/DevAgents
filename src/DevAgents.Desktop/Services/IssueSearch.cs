// -----------------------------------------------------------------------
// <copyright file="IssueSearch.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal static class IssueSearch
{
    public static IReadOnlyList<ObservedIssue> Apply(IReadOnlyList<ObservedIssue> observed, IReadOnlyList<ManagedIssue> managed,
        string query, string? currentLogin)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return observed.OrderByDescending(item => item.Issue.Number).ToArray();
        }

        var references = managed.ToDictionary(item => item.Source.Issue.Id, item => item.Reference);
        var terms = new List<SearchTerm>();
        var sort = SortOrder.Unspecified;
        foreach (var queryToken in IssueQuery.Tokenize(query))
        {
            if (IssueQuery.IsObsoleteQualifier(queryToken.Qualifier)
                || (IssueQuery.IsQualifier(queryToken.Qualifier) && queryToken.Value.Length == 0))
            {
                continue;
            }

            var qualifier = queryToken.Qualifier.ToUpperInvariant();
            var value = queryToken.Value;
            if (qualifier == "SORT" && TryReadSort(value, out var order))
            {
                sort = order;
                continue;
            }

            terms.Add(new(queryToken));
        }

        var matches = observed.Where(item => terms.All(term => term.Matches(item.Issue,
            references.GetValueOrDefault(item.Issue.Id), currentLogin)));
        return sort switch
        {
            SortOrder.Oldest => matches.OrderBy(item => item.Issue.CreatedAt ?? DateTimeOffset.MinValue)
                .ThenBy(item => item.Issue.Number).ToArray(),
            SortOrder.RecentlyUpdated => matches.OrderByDescending(item => item.Issue.UpdatedAt)
                .ThenByDescending(item => item.Issue.Number).ToArray(),
            SortOrder.LeastRecentlyUpdated => matches.OrderBy(item => item.Issue.UpdatedAt).ThenBy(item => item.Issue.Number).ToArray(),
            SortOrder.Newest => matches.OrderByDescending(item => item.Issue.CreatedAt ?? DateTimeOffset.MinValue)
                .ThenByDescending(item => item.Issue.Number).ToArray(),
            _ => matches.OrderByDescending(item => item.Issue.Number).ToArray(),
        };
    }

    private static bool TryReadSort(string value, out SortOrder sort)
    {
        sort = value.ToUpperInvariant() switch
        {
            "CREATED-ASC" => SortOrder.Oldest,
            "CREATED-DESC" => SortOrder.Newest,
            "UPDATED-ASC" => SortOrder.LeastRecentlyUpdated,
            "UPDATED-DESC" => SortOrder.RecentlyUpdated,
            _ => SortOrder.Unspecified,
        };
        return sort != SortOrder.Unspecified;
    }

    private enum SortOrder
    {
        Unspecified = 0,

        Newest = 1,

        Oldest = 2,

        RecentlyUpdated = 3,

        LeastRecentlyUpdated = 4,
    }

    private sealed class SearchTerm
    {
        private readonly string _qualifier;

        private readonly string _value;

        private readonly bool _negated;

        private readonly bool _quotedValue;

        private readonly string? _fieldName;

        public SearchTerm(IssueQueryToken token)
        {
            _negated = token.Raw.Length > 1 && token.Raw[0] == '-';
            _quotedValue = token.IsQuotedValue;
            var qualifier = token.Qualifier.TrimStart('-').ToUpperInvariant();
            _fieldName = IssueQuery.GetFieldName(qualifier);
            if ((_fieldName is not null || qualifier is "TYPE" or "LABEL" or "AUTHOR" or "ASSIGNEE" or "MILESTONE"
                or "NO" or "CREATED" or "UPDATED") && token.Value.Length > 0)
            {
                _qualifier = qualifier;
                _value = token.Value;
            }
            else
            {
                _qualifier = "";
                _value = _negated ? token.Text[1..] : token.Text;
            }
        }

        public bool Matches(NativeIssue issue, string? reference, string? currentLogin)
        {
            var match = _fieldName is not null ? MatchesField(issue) : _qualifier switch
            {
                "TYPE" => Equal(issue.IssueType, _value),
                "LABEL" => _value.Split(',').Any(label => issue.Labels.Any(item => Equal(item.Name, label))),
                "AUTHOR" => MatchesLogin(issue.Author?.Login, currentLogin),
                "ASSIGNEE" => issue.Assignees.Any(item => MatchesLogin(item.Login, currentLogin)),
                "MILESTONE" => Equal(issue.Milestone?.Title, _value),
                "CREATED" => MatchesTimestamp(issue.CreatedAt),
                "UPDATED" => MatchesTimestamp(issue.UpdatedAt),
                "NO" => MatchesMissingField(issue),
                _ => MatchesText(issue, reference),
            };
            return _negated ? !match : match;
        }

        private bool MatchesMissingField(NativeIssue issue)
        {
            return _value.ToUpperInvariant() switch
            {
                "ASSIGNEE" => issue.Assignees.Count == 0,
                "LABEL" => issue.Labels.Count == 0,
                "MILESTONE" => issue.Milestone is null,
                "TYPE" => string.IsNullOrWhiteSpace(issue.IssueType),
                _ => IssueQuery.GetFieldName(_value) is { } name && !issue.Fields.Any(field => Equal(field.Name, name)),
            };
        }

        private bool MatchesField(NativeIssue issue)
        {
            var alternatives = _quotedValue ? [_value,] : _value.Split(',', StringSplitOptions.TrimEntries);
            return issue.Fields.Any(field => Equal(field.Name, _fieldName) && alternatives.Any(value =>
                (!_quotedValue && value == "*") || MatchesFieldValue(field, value)));
        }

        private static bool MatchesFieldValue(NativeIssueField field, string value)
        {
            if (Equal(field.Value, value))
            {
                return true;
            }

            return field.DataType switch
            {
                "number" => TryReadNumber(field.Value, out var number) && MatchesComparable(number, value, TryReadNumber),
                "date" => TryReadDate(field.Value, out var date) && MatchesComparable(date, value, TryReadDate),
                _ => false,
            };
        }

        private bool MatchesTimestamp(DateTimeOffset? timestamp)
        {
            return timestamp is { } time && MatchesComparable(DateOnly.FromDateTime(time.LocalDateTime), _value, TryReadDate);
        }

        private delegate bool TryReadValueHandler<T>(string text, out T value);

        private static bool MatchesComparable<T>(T actual, string filter, TryReadValueHandler<T> parse)
            where T : IComparable<T>
        {
            var range = filter.IndexOf("..", StringComparison.Ordinal);
            if (range >= 0)
            {
                return parse(filter[..range], out var first) && parse(filter[(range + 2)..], out var last)
                    && actual.CompareTo(first) >= 0 && actual.CompareTo(last) <= 0;
            }

            var operand = filter.TrimStart('>', '<', '=');
            if (!parse(operand, out var expected))
            {
                return false;
            }

            var result = actual.CompareTo(expected);
            return filter[..(filter.Length - operand.Length)] switch
            {
                ">" => result > 0,
                ">=" => result >= 0,
                "<" => result < 0,
                "<=" => result <= 0,
                "" or "=" => result == 0,
                _ => false,
            };
        }

        private static bool TryReadDate(string text, out DateOnly value)
        {
            return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
        }

        private static bool TryReadNumber(string text, out decimal value)
        {
            return decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private bool MatchesText(NativeIssue issue, string? reference)
        {
            var number = issue.Number.ToString(CultureInfo.InvariantCulture);
            if (_value.StartsWith('#', StringComparison.Ordinal))
            {
                return Equal(reference, _value) || Equal("#" + number, _value);
            }

            return Contains(issue.Title) || Contains(issue.Body) || Contains(number) || Contains(reference)
                || Contains(issue.Author?.Login) || Contains(issue.IssueType) || issue.Labels.Any(item => Contains(item.Name))
                || issue.Fields.Any(field => Contains(field.Name) || Contains(field.Value));
        }

        private bool MatchesLogin(string? login, string? currentLogin)
        {
            return login is not null && (_value == "*" || Equal(login, Equal(_value, "@me") ? currentLogin : _value.TrimStart('@')));
        }

        private bool Contains(string? text)
        {
            return text?.Contains(_value, StringComparison.OrdinalIgnoreCase) == true;
        }

        private static bool Equal(string? left, string? right)
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }
}