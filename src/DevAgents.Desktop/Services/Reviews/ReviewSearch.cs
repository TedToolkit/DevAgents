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

        var terms = new List<SearchTerm>();
        var sort = SortOrder.Unspecified;
        var needsReference = false;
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

            var term = new SearchTerm(queryToken);
            needsReference |= term.NeedsReference;
            terms.Add(term);
        }

        Dictionary<(Uri NativeUrl, long NativeId), string>? references = null;
        if (needsReference && managed.Count > 0)
        {
            references = new(managed.Count);
            foreach (var item in managed)
            {
                references.TryAdd((item.NativeUrl, item.NativeId), item.Reference);
            }
        }

        var selectedProjects = terms.Where(term => term.IsPositiveProject).ToArray();
        var constraints = terms.Where(term => !term.IsPositiveProject).ToArray();
        var matches = observed.Where(item =>
        {
            string? reference = null;
            references?.TryGetValue((item.PullRequest.Url, item.PullRequest.Id), out reference);

            var login = projectLogin is null ? currentLogin : projectLogin(item);
            var path = projectPath?.Invoke(item);
            return MatchesConstraints(constraints, item.PullRequest, reference, login, path)
                && MatchesAnyProject(selectedProjects, item.PullRequest, reference, login, path);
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

    private static bool MatchesConstraints(
        SearchTerm[] constraints,
        NativePullRequest pullRequest,
        string? reference,
        string? login,
        string? path)
    {
        foreach (var term in constraints)
        {
            if (!term.Matches(pullRequest, reference, login, path))
            {
                return false;
            }
        }

        return true;
    }

    private static bool MatchesAnyProject(
        SearchTerm[] selectedProjects,
        NativePullRequest pullRequest,
        string? reference,
        string? login,
        string? path)
    {
        if (selectedProjects.Length == 0)
        {
            return true;
        }

        foreach (var term in selectedProjects)
        {
            if (term.Matches(pullRequest, reference, login, path))
            {
                return true;
            }
        }

        return false;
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

        private readonly string[]? _labels;

        private readonly IssueDateFilter? _dateFilter;

        private readonly bool? _expectedDraft;

        private readonly string? _missingField;

        private readonly bool _isMe;

        private readonly string _normalizedLogin;

        private readonly int? _referenceNumber;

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

            _labels = _qualifier == "LABEL" ? _value.Split(',') : null;
            _dateFilter = _qualifier is "CREATED" or "UPDATED" && IssueDateFilter.TryParse(_value, out var filter) ? filter : null;
            _expectedDraft = ParseExpectedDraft(_qualifier, _value);
            _missingField = _qualifier == "NO" && ReviewQuery.SupportsPresence(_value) ? _value.ToUpperInvariant() : null;
            _isMe = Equal(_value, "@me");
            _normalizedLogin = _value.TrimStart('@');
            _referenceNumber = _qualifier.Length == 0
                && (_value.StartsWith('#', StringComparison.Ordinal) || _value.StartsWith('!', StringComparison.Ordinal))
                && int.TryParse(_value.AsSpan(1), CultureInfo.InvariantCulture, out var parsed)
                ? parsed : null;
        }

        public bool NeedsReference
        {
            get
            {
                return _qualifier.Length == 0;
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
                "REVIEWER" => MatchesAnyAccount(pullRequest.Reviewers, currentLogin),
                "AUTHOR" => MatchesLogin(pullRequest.Author?.Login, currentLogin),
                "ASSIGNEE" => MatchesAnyAccount(pullRequest.Assignees, currentLogin),
                "LABEL" => MatchesAnyLabel(pullRequest.Labels),
                "MILESTONE" => Equal(pullRequest.Milestone?.Title, _value),
                "BASE" => Equal(pullRequest.TargetBranch, _value),
                "HEAD" => Equal(pullRequest.SourceBranch, _value),
                "IS" or "DRAFT" => _expectedDraft is { } expected && pullRequest.IsDraft == expected,
                "CREATED" => MatchesTimestamp(pullRequest.CreatedAt),
                "UPDATED" => MatchesTimestamp(pullRequest.UpdatedAt),
                "PROJECT" => Equal(projectPath, _value),
                "NO" => _missingField is not null && !HasValue(pullRequest, _missingField),
                _ => MatchesText(pullRequest, reference),
            };
            return _negated ? !match : match;
        }

        private static bool? ParseExpectedDraft(string qualifier, string value)
        {
            if (qualifier == "IS")
            {
                return value.ToUpperInvariant() switch
                {
                    "DRAFT" => true,
                    "READY" => false,
                    _ => null,
                };
            }

            return qualifier == "DRAFT" && bool.TryParse(value, out var expected) ? expected : null;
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

        private bool MatchesAnyAccount(IReadOnlyList<NativeAccount> accounts, string? currentLogin)
        {
            foreach (var account in accounts)
            {
                if (MatchesLogin(account.Login, currentLogin))
                {
                    return true;
                }
            }

            return false;
        }

        private bool MatchesAnyLabel(IReadOnlyList<NativeLabel> labels)
        {
            if (_labels is null)
            {
                return false;
            }

            foreach (var label in _labels)
            {
                foreach (var item in labels)
                {
                    if (Equal(item.Name, label))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private bool MatchesTimestamp(DateTimeOffset? timestamp)
        {
            return timestamp is { } time && _dateFilter is { } filter
                && filter.Matches(DateOnly.FromDateTime(time.LocalDateTime));
        }

        private bool MatchesText(NativePullRequest pullRequest, string? reference)
        {
            if (_referenceNumber is { } refNumber)
            {
                return pullRequest.Number == refNumber || Equal(reference, _value);
            }

            if (_value.StartsWith('#', StringComparison.Ordinal) || _value.StartsWith('!', StringComparison.Ordinal))
            {
                return Equal(reference, _value);
            }

            var number = pullRequest.Number.ToString(CultureInfo.InvariantCulture);
            if (Contains(pullRequest.Title) || Contains(pullRequest.Body) || Contains(number) || Contains(reference)
                || Contains(pullRequest.SourceBranch) || Contains(pullRequest.TargetBranch)
                || Contains(pullRequest.Author?.Login))
            {
                return true;
            }

            foreach (var reviewer in pullRequest.Reviewers)
            {
                if (Contains(reviewer.Login))
                {
                    return true;
                }
            }

            foreach (var assignee in pullRequest.Assignees)
            {
                if (Contains(assignee.Login))
                {
                    return true;
                }
            }

            foreach (var label in pullRequest.Labels)
            {
                if (Contains(label.Name))
                {
                    return true;
                }
            }

            return false;
        }

        private bool MatchesLogin(string? login, string? currentLogin)
        {
            return login is not null && Equal(login, _isMe ? currentLogin : _normalizedLogin);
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