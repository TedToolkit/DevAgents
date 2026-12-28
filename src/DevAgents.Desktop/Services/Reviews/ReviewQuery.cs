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
        var pullRequests = observation?.Reviews.Select(item => item.PullRequest).Where(item => item.IsOpen).ToArray()
            ?? Array.Empty<NativePullRequest>();
        var options = new List<IssueQueryOption>(_commonOptions);
        foreach (var qualifier in _presenceQualifiers)
        {
            StructuredQueryEngine.AddPresenceOptions(options, qualifier);
        }

        options.AddRange(pullRequests.SelectMany(item => item.Reviewers)
            .Select(account => new IssueQueryOption("reviewer", account.Login)));
        options.AddRange(pullRequests.Select(item => item.Author?.Login).OfType<string>()
            .Select(value => new IssueQueryOption("author", value)));
        options.AddRange(pullRequests.SelectMany(item => item.Assignees)
            .Select(account => new IssueQueryOption("assignee", account.Login)));
        options.AddRange(pullRequests.SelectMany(item => item.Labels)
            .Select(label => new IssueQueryOption("label", label.Name, label.Color)));
        options.AddRange(pullRequests.Select(item => item.Milestone).OfType<NativeMilestone>()
            .Select(milestone => new IssueQueryOption("milestone", milestone.Title)));
        options.AddRange(pullRequests.Where(item => !string.IsNullOrWhiteSpace(item.TargetBranch))
            .Select(item => new IssueQueryOption("base", item.TargetBranch)));
        options.AddRange(pullRequests.Where(item => !string.IsNullOrWhiteSpace(item.SourceBranch))
            .Select(item => new IssueQueryOption("head", item.SourceBranch)));

        StructuredQueryEngine.AddDateOptions(options, "created", pullRequests.Select(item => item.CreatedAt).OfType<DateTimeOffset>());
        StructuredQueryEngine.AddDateOptions(options, "updated", pullRequests.Select(item => item.UpdatedAt));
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