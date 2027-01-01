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

    internal static StructuredQueryEngine Engine { get; } = new(
        ["author", "label", "milestone", "assignee", "type", "no", "sort", "priority", "effort", "created", "updated", "project",],
        ["author", "assignee", "label", "milestone", "type",],
        ["author", "milestone", "type", "project",],
        ["is", "state",],
        supportsFieldQualifiers: true);

    public static StructuredSearch<ObservedIssue, ManagedIssue> Search { get; } = new(
        Engine, token => new IssueSearchTerm(token), row => new(row.Issue),
        item =>
        {
            var issue = item.Source.Issue;
            return (issue.Url, issue.Id, item.Reference);
        });

    public static IReadOnlyList<QueryOption> Options(IssueObservation? observation)
    {
        var issues = observation?.Issues.Select(item => item.Issue).Where(issue => issue.IsOpen).ToArray() ?? Array.Empty<NativeIssue>();
        var choices = observation?.Choices;
        var options = new List<QueryOption>()
        {
            new("author", "@me"), new("assignee", "@me"),
        };
        Engine.AddStandardOptions(options);
        options.AddRange(issues.Select(issue => issue.Author?.Login).OfType<string>()
            .Select(value => new QueryOption("author", value)));
        options.AddRange((choices?.Assignees ?? []).Concat(issues.SelectMany(issue => issue.Assignees))
            .Select(account => new QueryOption("assignee", account.Login)));
        options.AddRange((choices?.Labels ?? []).Concat(issues.SelectMany(issue => issue.Labels))
            .Select(label => new QueryOption("label", label.Name, label.Color)));
        options.AddRange((choices?.Milestones ?? []).Concat(issues.Select(issue => issue.Milestone).OfType<NativeMilestone>())
            .Select(milestone => new QueryOption("milestone", milestone.Title)));
        options.AddRange(issues.Where(issue => !string.IsNullOrEmpty(issue.IssueType))
            .Select(issue => new QueryOption("type", issue.IssueType!, IssueLabelBrushConverter.TypeColor(issue))));
        var fields = issues.SelectMany(issue => issue.Fields ?? []).ToArray();
        options.AddRange(fields.Where(field => !string.IsNullOrWhiteSpace(field.Value))
            .Select(field => new QueryOption(StructuredQueryEngine.FieldQualifier(field.Name), field.Value, field.Color)));
        foreach (var qualifier in fields.Select(field => StructuredQueryEngine.FieldQualifier(field.Name))
            .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            StructuredQueryEngine.AddPresenceOptions(options, qualifier);
        }

        StructuredQueryEngine.AddDateOptions(options, "created", issues.Select(issue => issue.CreatedAt).OfType<DateTimeOffset>());
        StructuredQueryEngine.AddDateOptions(options, "updated", issues.Select(issue => issue.UpdatedAt));
        return StructuredQueryEngine.OrderOptions(options);
    }
}