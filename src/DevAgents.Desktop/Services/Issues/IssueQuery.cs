// -----------------------------------------------------------------------
// <copyright file="IssueQuery.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal static class IssueQuery
{
    public const string DEFAULT_QUERY = WorkspaceScopeOverrides.DEFAULT_ISSUE_QUERY;

    private static readonly string[] _presenceQualifiers = ["author", "assignee", "label", "milestone", "type",];

    private static readonly IssueQueryOption[] _commonOptions =
    [
        new("author", "@me"), new("assignee", "@me"), new("sort", "created-desc"), new("sort", "created-asc"),
        new("sort", "updated-desc"), new("sort", "updated-asc"),
    ];

    internal static StructuredQueryEngine Engine { get; } = new(
        ["author", "label", "milestone", "assignee", "type", "no", "sort", "priority", "effort", "created", "updated", "project",],
        _presenceQualifiers,
        ["author", "milestone", "type", "project",],
        ["is", "state",],
        supportsFieldQualifiers: true);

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

    public static bool IsFieldQualifier(string qualifier)
    {
        return Engine.IsFieldQualifier(qualifier);
    }

    public static bool SupportsPresence(string qualifier)
    {
        return Engine.SupportsPresence(qualifier);
    }

    public static string? GetFieldName(string qualifier)
    {
        return StructuredQueryEngine.GetFieldName(qualifier);
    }

    public static string FieldQualifier(string name)
    {
        return StructuredQueryEngine.FieldQualifier(name);
    }

    public static IReadOnlyList<IssueQueryOption> Options(IssueObservation? observation)
    {
        var issues = observation?.Issues.Select(item => item.Issue).Where(issue => issue.IsOpen).ToArray() ?? Array.Empty<NativeIssue>();
        var choices = observation?.Choices;
        var options = new List<IssueQueryOption>(_commonOptions);
        foreach (var qualifier in _presenceQualifiers)
        {
            StructuredQueryEngine.AddPresenceOptions(options, qualifier);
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
            StructuredQueryEngine.AddPresenceOptions(options, qualifier);
        }

        StructuredQueryEngine.AddDateOptions(options, "created", issues.Select(issue => issue.CreatedAt).OfType<DateTimeOffset>());
        StructuredQueryEngine.AddDateOptions(options, "updated", issues.Select(issue => issue.UpdatedAt));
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