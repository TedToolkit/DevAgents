// -----------------------------------------------------------------------
// <copyright file="ReviewQuery.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal static class ReviewQuery
{
    public const string DEFAULT_QUERY = WorkspaceScopeOverrides.DEFAULT_REVIEW_QUERY;

    private static readonly string[] _presenceQualifiers = ["reviewer", "author", "assignee", "label", "milestone",];

    private static readonly IssueQueryOption[] _commonOptions =
    [
        new("reviewer", "@me"), new("author", "@me"), new("assignee", "@me"),
        new("is", "draft"), new("is", "ready"),
        new("sort", "created-desc"), new("sort", "created-asc"),
        new("sort", "updated-desc"), new("sort", "updated-asc"),
    ];

    internal static StructuredQueryEngine Engine { get; } = new(
        [
            "reviewer", "author", "assignee", "label", "milestone", "base", "head",
            "is", "draft", "no", "sort", "created", "updated", "project",
        ],
        _presenceQualifiers,
        ["author", "milestone", "base", "head", "is", "draft", "project",],
        ["state",],
        supportsFieldQualifiers: false);

    public static IEnumerable<IssueQueryToken> Tokenize(string query)
    {
        return StructuredQueryEngine.Tokenize(query);
    }

    public static bool IsQualifier(string qualifier)
    {
        return Engine.IsQualifier(qualifier);
    }

    public static bool IsTimeQualifier(string qualifier)
    {
        return StructuredQueryEngine.IsTimeQualifier(qualifier);
    }

    public static bool SupportsPresence(string qualifier)
    {
        return Engine.SupportsPresence(qualifier);
    }

    public static IReadOnlyList<IssueQueryOption> Options(ReviewObservation? observation)
    {
        var options = new List<IssueQueryOption>(_commonOptions.Length + 32);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(IssueQueryOption option)
        {
            if (!seen.Add(option.Term))
            {
                return;
            }

            options.Add(option);
        }

        foreach (var option in _commonOptions)
        {
            Add(option);
        }

        foreach (var qualifier in _presenceQualifiers)
        {
            StructuredQueryEngine.AddPresenceOptions(options, qualifier);
        }

        if (observation is { Reviews.Count: > 0, })
        {
            var createdDates = new List<DateTimeOffset>();
            var updatedDates = new List<DateTimeOffset>();
            foreach (var observed in observation.Reviews)
            {
                var pr = observed.PullRequest;
                if (!pr.IsOpen)
                {
                    continue;
                }

                foreach (var reviewer in pr.Reviewers)
                {
                    Add(new("reviewer", reviewer.Login));
                }

                if (pr.Author?.Login is { } authorLogin)
                {
                    Add(new("author", authorLogin));
                }

                foreach (var assignee in pr.Assignees)
                {
                    Add(new("assignee", assignee.Login));
                }

                foreach (var label in pr.Labels)
                {
                    Add(new("label", label.Name, label.Color));
                }

                if (pr.Milestone is { } milestone)
                {
                    Add(new("milestone", milestone.Title));
                }

                if (!string.IsNullOrWhiteSpace(pr.TargetBranch))
                {
                    Add(new("base", pr.TargetBranch));
                }

                if (!string.IsNullOrWhiteSpace(pr.SourceBranch))
                {
                    Add(new("head", pr.SourceBranch));
                }

                if (pr.CreatedAt is { } createdAt)
                {
                    createdDates.Add(createdAt);
                }

                updatedDates.Add(pr.UpdatedAt);
            }

            StructuredQueryEngine.AddDateOptions(options, "created", createdDates);
            StructuredQueryEngine.AddDateOptions(options, "updated", updatedDates);
        }

        return options.DistinctBy(option => option.Term, StringComparer.OrdinalIgnoreCase)
            .OrderBy(option => option.Value, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static IReadOnlyList<IssueQuerySuggestion> Suggest(string query, int caret, IReadOnlyList<IssueQueryOption> options)
    {
        return Engine.Suggest(query, caret, options);
    }

    public static IReadOnlyList<IssueQueryChip> Chips(string query, IReadOnlyList<IssueQueryOption> options, bool commitTrailing = true)
    {
        return Engine.Chips(query, options, commitTrailing);
    }

    public static bool IsObsoleteQualifier(string qualifier)
    {
        return Engine.IsObsoleteQualifier(qualifier);
    }

    public static string RemoveObsoleteTerms(string query, bool commitTrailing)
    {
        return Engine.RemoveObsoleteTerms(query, commitTrailing);
    }

    public static string Compose(IEnumerable<IssueQueryChip> chips, string text)
    {
        return StructuredQueryEngine.Compose(chips, text);
    }

    public static string Draft(string query, IReadOnlyList<IssueQueryChip> chips)
    {
        return StructuredQueryEngine.Draft(query, chips);
    }

    public static string Toggle(string query, IssueQueryOption option)
    {
        return Engine.Toggle(query, option);
    }

    public static string Set(string query, IssueQueryOption option)
    {
        return Engine.Set(query, option);
    }

    public static string RemoveDuplicateFilters(string query, bool commitTrailing)
    {
        return Engine.RemoveDuplicateFilters(query, commitTrailing);
    }

    public static string Remove(string query, IssueQueryToken token)
    {
        return StructuredQueryEngine.Remove(query, token);
    }
}