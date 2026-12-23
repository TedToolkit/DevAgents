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
        string query, string? currentLogin, Func<ObservedIssue, string?>? projectPath = null,
        Func<ObservedIssue, string?>? projectLogin = null)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return observed.OrderByDescending(item => item.Issue.Number).ToArray();
        }

        var references = managed.GroupBy(item => (item.Source.Issue.Url, item.Source.Issue.Id))
            .ToDictionary(group => group.Key, group => group.First().Reference);
        var terms = new List<SearchTerm>();
        var sort = SortOrder.Unspecified;
        foreach (var queryToken in IssueQuery.Tokenize(query))
        {
            if (IssueQuery.IsObsoleteQualifier(queryToken.Qualifier)
                || (IssueQuery.IsQualifier(queryToken.Qualifier) && queryToken.Value.Length == 0)
                || (IssueQuery.IsTimeQualifier(queryToken.Qualifier) && !IssueDateFilter.TryParse(queryToken.Value, out _)))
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

        var selectedProjects = terms.Where(term => term.IsPositiveProject).ToArray();
        var constraints = terms.Where(term => !term.IsPositiveProject).ToArray();
        var matches = observed.Where(item =>
        {
            var reference = references.GetValueOrDefault((item.Issue.Url, item.Issue.Id));
            var login = projectLogin is null ? currentLogin : projectLogin(item);
            var path = projectPath?.Invoke(item);
            return constraints.All(term => term.Matches(item.Issue, reference, login, path))
                && (selectedProjects.Length == 0 || selectedProjects.Any(term => term.Matches(item.Issue, reference, login, path)));
        });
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

        private readonly bool _anyValue;

        private readonly IReadOnlyList<(string Value, bool Quoted)> _fieldValues;

        private readonly string? _fieldName;

        public SearchTerm(IssueQueryToken token)
        {
            _negated = token.Raw.Length > 1 && token.Raw[0] == '-';
            _anyValue = token.IsAnyValue;
            var qualifier = token.Qualifier.TrimStart('-').ToUpperInvariant();
            _fieldName = IssueQuery.GetFieldName(qualifier);
            _fieldValues = _fieldName is not null ? token.FieldValues() : [];
            if ((_fieldName is not null || qualifier is "TYPE" or "LABEL" or "AUTHOR" or "ASSIGNEE" or "MILESTONE"
                or "NO" or "CREATED" or "UPDATED" or "PROJECT") && token.Value.Length > 0)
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

        public bool IsPositiveProject
        {
            get
            {
                return _qualifier == "PROJECT" && !_negated;
            }
        }

        public bool Matches(NativeIssue issue, string? reference, string? currentLogin, string? projectPath)
        {
            if (_anyValue && _fieldName is null && IssueQuery.SupportsPresence(_qualifier))
            {
                return HasValue(issue, _qualifier) != _negated;
            }

            var match = _fieldName is not null ? MatchesField(issue) : _qualifier switch
            {
                "TYPE" => Equal(issue.IssueType, _value),
                "LABEL" => _value.Split(',').Any(label => issue.Labels.Any(item => Equal(item.Name, label))),
                "AUTHOR" => MatchesLogin(issue.Author?.Login, currentLogin),
                "ASSIGNEE" => issue.Assignees.Any(item => MatchesLogin(item.Login, currentLogin)),
                "MILESTONE" => Equal(issue.Milestone?.Title, _value),
                "CREATED" => MatchesTimestamp(issue.CreatedAt),
                "UPDATED" => MatchesTimestamp(issue.UpdatedAt),
                "PROJECT" => Equal(projectPath, _value),
                "NO" => MatchesMissingField(issue),
                _ => MatchesText(issue, reference),
            };
            return _negated ? !match : match;
        }

        private bool MatchesMissingField(NativeIssue issue)
        {
            return IssueQuery.SupportsPresence(_value) && !HasValue(issue, _value.ToUpperInvariant());
        }

        private static bool HasValue(NativeIssue issue, string qualifier)
        {
            return qualifier switch
            {
                "AUTHOR" => !string.IsNullOrWhiteSpace(issue.Author?.Login),
                "ASSIGNEE" => issue.Assignees.Count > 0,
                "LABEL" => issue.Labels.Count > 0,
                "MILESTONE" => issue.Milestone is not null,
                "TYPE" => !string.IsNullOrWhiteSpace(issue.IssueType),
                _ => IssueQuery.GetFieldName(qualifier) is { } name && issue.Fields?.Any(field => Equal(field.Name, name)
                    && !string.IsNullOrWhiteSpace(field.Value)) == true,
            };
        }

        private bool MatchesField(NativeIssue issue)
        {
            return issue.Fields?.Any(field => Equal(field.Name, _fieldName) && _fieldValues.Any(value =>
                !value.Quoted && value.Value == "*" ? !string.IsNullOrWhiteSpace(field.Value)
                    : MatchesFieldValue(field, value.Value))) == true;
        }

        private static bool MatchesFieldValue(NativeIssueField field, string value)
        {
            if (Equal(field.Value, value))
            {
                return true;
            }

            return field.DataType switch
            {
                "number" => TryReadNumber(field.Value, out var number) && MatchesNumber(number, value),
                "date" => IssueDateFilter.TryParse(field.Value, out var date) && IssueDateFilter.TryParse(value, out var filter)
                    && filter.Matches(date.First),
                _ => false,
            };
        }

        private bool MatchesTimestamp(DateTimeOffset? timestamp)
        {
            return timestamp is { } time && IssueDateFilter.TryParse(_value, out var filter)
                && filter.Matches(DateOnly.FromDateTime(time.LocalDateTime));
        }

        private static bool MatchesNumber(decimal actual, string filter)
        {
            var range = filter.IndexOf("..", StringComparison.Ordinal);
            if (range >= 0)
            {
                return TryReadNumber(filter[..range], out var first) && TryReadNumber(filter[(range + 2)..], out var last)
                    && actual >= first && actual <= last;
            }

            var operand = filter.TrimStart('>', '<', '=');
            if (!TryReadNumber(operand, out var expected))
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
                || issue.Fields?.Any(field => Contains(field.Name) || Contains(field.Value)) == true;
        }

        private bool MatchesLogin(string? login, string? currentLogin)
        {
            return login is not null && Equal(login, Equal(_value, "@me") ? currentLogin : _value.TrimStart('@'));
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