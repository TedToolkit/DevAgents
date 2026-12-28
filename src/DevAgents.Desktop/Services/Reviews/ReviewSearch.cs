// -----------------------------------------------------------------------
// <copyright file="ReviewSearch.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal static class ReviewSearch
{
    public static IReadOnlyList<ObservedReview> Apply(
        IReadOnlyList<ObservedReview> observed,
        IReadOnlyList<ManagedReview> managed,
        string query,
        string? currentLogin,
        Func<ObservedReview, string?>? projectPath = null,
        Func<ObservedReview, string?>? projectLogin = null)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return observed.OrderByDescending(item => item.PullRequest.Number).ToArray();
        }

        var references = managed.GroupBy(item => (item.NativeUrl, item.NativeId))
            .ToDictionary(group => group.Key, group => group.First().Reference);
        var terms = new List<SearchTerm>();
        var sort = SortOrder.Unspecified;
        foreach (var queryToken in ReviewQuery.Tokenize(query))
        {
            if (ReviewQuery.IsObsoleteQualifier(queryToken.Qualifier)
                || (ReviewQuery.IsQualifier(queryToken.Qualifier) && queryToken.Value.Length == 0)
                || (ReviewQuery.IsTimeQualifier(queryToken.Qualifier) && !IssueDateFilter.TryParse(queryToken.Value, out _)))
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
            var reference = references.GetValueOrDefault((item.PullRequest.Url, item.PullRequest.Id));
            var login = projectLogin is null ? currentLogin : projectLogin(item);
            var path = projectPath?.Invoke(item);
            return constraints.All(term => term.Matches(item.PullRequest, reference, login, path))
                && (selectedProjects.Length == 0 || selectedProjects.Any(term => term.Matches(item.PullRequest, reference, login, path)));
        });
        return sort switch
        {
            SortOrder.Oldest => matches.OrderBy(item => item.PullRequest.CreatedAt ?? DateTimeOffset.MinValue)
                .ThenBy(item => item.PullRequest.Number).ToArray(),
            SortOrder.RecentlyUpdated => matches.OrderByDescending(item => item.PullRequest.UpdatedAt)
                .ThenByDescending(item => item.PullRequest.Number).ToArray(),
            SortOrder.LeastRecentlyUpdated => matches.OrderBy(item => item.PullRequest.UpdatedAt)
                .ThenBy(item => item.PullRequest.Number).ToArray(),
            SortOrder.Newest => matches.OrderByDescending(item => item.PullRequest.CreatedAt ?? DateTimeOffset.MinValue)
                .ThenByDescending(item => item.PullRequest.Number).ToArray(),
            _ => matches.OrderByDescending(item => item.PullRequest.Number).ToArray(),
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

        public SearchTerm(IssueQueryToken token)
        {
            _negated = token.Raw.Length > 1 && token.Raw[0] == '-';
            _anyValue = token.IsAnyValue;
            var qualifier = token.Qualifier.TrimStart('-').ToUpperInvariant();
            if (qualifier is "REVIEWER" or "AUTHOR" or "ASSIGNEE" or "LABEL" or "MILESTONE"
                or "BASE" or "HEAD" or "IS" or "DRAFT" or "NO" or "CREATED" or "UPDATED" or "PROJECT"
                && token.Value.Length > 0)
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

        public bool Matches(NativePullRequest pullRequest, string? reference, string? currentLogin, string? projectPath)
        {
            if (_anyValue && ReviewQuery.SupportsPresence(_qualifier))
            {
                return HasValue(pullRequest, _qualifier) != _negated;
            }

            var match = _qualifier switch
            {
                "REVIEWER" => pullRequest.Reviewers.Any(item => MatchesLogin(item.Login, currentLogin)),
                "AUTHOR" => MatchesLogin(pullRequest.Author?.Login, currentLogin),
                "ASSIGNEE" => pullRequest.Assignees.Any(item => MatchesLogin(item.Login, currentLogin)),
                "LABEL" => _value.Split(',').Any(label => pullRequest.Labels.Any(item => Equal(item.Name, label))),
                "MILESTONE" => Equal(pullRequest.Milestone?.Title, _value),
                "BASE" => Equal(pullRequest.TargetBranch, _value),
                "HEAD" => Equal(pullRequest.SourceBranch, _value),
                "IS" => MatchesIs(pullRequest),
                "DRAFT" => MatchesDraft(pullRequest),
                "CREATED" => MatchesTimestamp(pullRequest.CreatedAt),
                "UPDATED" => MatchesTimestamp(pullRequest.UpdatedAt),
                "PROJECT" => Equal(projectPath, _value),
                "NO" => MatchesMissingField(pullRequest),
                _ => MatchesText(pullRequest, reference),
            };
            return _negated ? !match : match;
        }

        private bool MatchesIs(NativePullRequest pullRequest)
        {
            return _value.ToUpperInvariant() switch
            {
                "DRAFT" => pullRequest.IsDraft,
                "READY" => !pullRequest.IsDraft,
                _ => false,
            };
        }

        private bool MatchesDraft(NativePullRequest pullRequest)
        {
            return bool.TryParse(_value, out var expected) && pullRequest.IsDraft == expected;
        }

        private bool MatchesMissingField(NativePullRequest pullRequest)
        {
            return ReviewQuery.SupportsPresence(_value) && !HasValue(pullRequest, _value.ToUpperInvariant());
        }

        private static bool HasValue(NativePullRequest pullRequest, string qualifier)
        {
            return qualifier switch
            {
                "REVIEWER" => pullRequest.Reviewers.Count > 0,
                "AUTHOR" => !string.IsNullOrWhiteSpace(pullRequest.Author?.Login),
                "ASSIGNEE" => pullRequest.Assignees.Count > 0,
                "LABEL" => pullRequest.Labels.Count > 0,
                "MILESTONE" => pullRequest.Milestone is not null,
                _ => false,
            };
        }

        private bool MatchesTimestamp(DateTimeOffset? timestamp)
        {
            return timestamp is { } time && IssueDateFilter.TryParse(_value, out var filter)
                && filter.Matches(DateOnly.FromDateTime(time.LocalDateTime));
        }

        private bool MatchesText(NativePullRequest pullRequest, string? reference)
        {
            var number = pullRequest.Number.ToString(CultureInfo.InvariantCulture);
            if (_value.StartsWith('#', StringComparison.Ordinal) || _value.StartsWith('!', StringComparison.Ordinal))
            {
                return Equal(reference, _value) || Equal("#" + number, _value) || Equal("!" + number, _value);
            }

            return Contains(pullRequest.Title) || Contains(pullRequest.Body) || Contains(number) || Contains(reference)
                || Contains(pullRequest.SourceBranch) || Contains(pullRequest.TargetBranch)
                || Contains(pullRequest.Author?.Login)
                || pullRequest.Reviewers.Any(item => Contains(item.Login))
                || pullRequest.Assignees.Any(item => Contains(item.Login))
                || pullRequest.Labels.Any(item => Contains(item.Name));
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