// -----------------------------------------------------------------------
// <copyright file="IssueSearch.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal static class IssueSearch
{
    public static IReadOnlyList<ObservedIssue> Apply(IReadOnlyList<ObservedIssue> observed, IReadOnlyList<ManagedIssue> managed,
        string query, string? currentLogin)
    {
        var references = managed.ToDictionary(item => item.Source.Issue.Id, item => item.Reference);
        var terms = new List<SearchTerm>();
        var sort = SortOrder.Newest;
        foreach (var token in Tokenize(query))
        {
            var separator = token.IndexOf(':', StringComparison.Ordinal);
            var qualifier = separator > 0 ? token[..separator].ToUpperInvariant() : "";
            var value = separator > 0 ? token[(separator + 1)..] : token;
            if (qualifier == "SORT" && TryReadSort(value, out var order))
            {
                sort = order;
                continue;
            }

            terms.Add(new(token));
        }

        var matches = observed.Where(item => terms.All(term => term.Matches(item.Issue,
            references.GetValueOrDefault(item.Issue.Id), currentLogin)));
        return sort switch
        {
            SortOrder.Oldest => matches.OrderBy(item => item.Issue.Number).ToArray(),
            SortOrder.RecentlyUpdated => matches.OrderByDescending(item => item.Issue.UpdatedAt)
                .ThenByDescending(item => item.Issue.Number).ToArray(),
            SortOrder.LeastRecentlyUpdated => matches.OrderBy(item => item.Issue.UpdatedAt).ThenBy(item => item.Issue.Number).ToArray(),
            _ => matches.OrderByDescending(item => item.Issue.Number).ToArray(),
        };
    }

    private static IEnumerable<string> Tokenize(string query)
    {
        var token = new StringBuilder();
        var quoted = false;
        foreach (var character in query)
        {
            if (character == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && char.IsWhiteSpace(character))
            {
                if (token.Length > 0)
                {
                    yield return token.ToString();
                    token.Clear();
                }
            }
            else
            {
                token.Append(character);
            }
        }

        if (token.Length == 0)
        {
            yield break;
        }

        yield return token.ToString();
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

        public SearchTerm(string token)
        {
            _negated = token.Length > 1 && token[0] == '-';
            var text = _negated ? token[1..] : token;
            var separator = text.IndexOf(':', StringComparison.Ordinal);
            var qualifier = separator > 0 ? text[..separator].ToUpperInvariant() : "";
            if (qualifier is "IS" or "STATE" or "TYPE" or "LABEL" or "AUTHOR" or "ASSIGNEE" or "MILESTONE" or "NO"
                && separator + 1 < text.Length)
            {
                _qualifier = qualifier;
                _value = text[(separator + 1)..];
            }
            else
            {
                _qualifier = "";
                _value = text;
            }
        }

        public bool Matches(NativeIssue issue, string? reference, string? currentLogin)
        {
            var match = _qualifier switch
            {
                "IS" => Equal(_value, "issue") || Equal(issue.State, _value),
                "TYPE" => Equal(_value, "issue") || Equal(issue.IssueType, _value),
                "STATE" => Equal(issue.State, _value),
                "LABEL" => _value.Split(',').Any(label => issue.Labels.Any(item => Equal(item.Name, label))),
                "AUTHOR" => MatchesLogin(issue.Author?.Login, currentLogin),
                "ASSIGNEE" => issue.Assignees.Any(item => MatchesLogin(item.Login, currentLogin)),
                "MILESTONE" => Equal(issue.Milestone?.Title, _value),
                "NO" => _value.ToUpperInvariant() switch
                {
                    "ASSIGNEE" => issue.Assignees.Count == 0,
                    "LABEL" => issue.Labels.Count == 0,
                    "MILESTONE" => issue.Milestone is null,
                    "TYPE" => string.IsNullOrWhiteSpace(issue.IssueType),
                    _ => false,
                },
                _ => MatchesText(issue, reference),
            };
            return _negated ? !match : match;
        }

        private bool MatchesText(NativeIssue issue, string? reference)
        {
            var number = issue.Number.ToString(CultureInfo.InvariantCulture);
            if (_value.StartsWith('#', StringComparison.Ordinal))
            {
                return Equal(reference, _value) || Equal("#" + number, _value);
            }

            return Contains(issue.Title) || Contains(issue.Body) || Contains(number) || Contains(reference)
                || Contains(issue.Author?.Login) || Contains(issue.IssueType) || issue.Labels.Any(item => Contains(item.Name));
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