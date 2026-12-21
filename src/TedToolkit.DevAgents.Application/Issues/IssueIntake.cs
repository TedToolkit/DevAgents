// -----------------------------------------------------------------------
// <copyright file="IssueIntake.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Issues;

public static class IssueIntake
{
    public static bool Matches(NativeIssue issue, IssueIntakeRule rule, long connectedAccountId)
    {
        ArgumentNullException.ThrowIfNull(issue);
        ArgumentNullException.ThrowIfNull(rule);
        var assignee = rule.AssigneeMode == AssigneeMode.ConnectedAccount ? connectedAccountId : rule.AssigneeId;
        return issue.State == "open" && (rule.AssigneeMode == AssigneeMode.Any || issue.Assignees.Any(item => item.Id == assignee))
            && rule.RequiredLabelIds.All(id => issue.Labels.Any(label => label.Id == id))
            && (rule.MilestoneId is null || rule.MilestoneId == issue.Milestone?.Id);
    }

    public static string Revision(NativeIssue issue, long repositoryId = 0)
    {
        ArgumentNullException.ThrowIfNull(issue);
        var canonical = JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 1,
            repositoryId = Id(repositoryId),
            issueId = Id(issue.Id),
            number = issue.Number,
            title = issue.Title,
            body = issue.Body,
            state = issue.State,
            stateReason = issue.StateReason,
            assignees = issue.Assignees.OrderBy(item => item.Id).Select(item => new { id = Id(item.Id), login = item.Login, }),
            labels = issue.Labels.OrderBy(item => item.Id).Select(item => new { id = Id(item.Id), name = item.Name, color = item.Color, }),
            milestone = issue.Milestone is { } milestone
                ? new { id = Id(milestone.Id), number = milestone.Number, title = milestone.Title, state = milestone.State, }
                : null,
        });
        return $"v1:{issue.UpdatedAt.UtcDateTime:O}:{Convert.ToHexStringLower(SHA256.HashData(canonical))}";
    }

    public static IReadOnlyList<ObservedIssue> Observe(IEnumerable<NativeIssue> issues, ProjectRegistration project, long accountId)
    {
        ArgumentNullException.ThrowIfNull(issues);
        ArgumentNullException.ThrowIfNull(project);
        var result = new Dictionary<long, ObservedIssue>();
        foreach (var issue in issues)
        {
            var observed = new ObservedIssue(issue, Revision(issue, project.Identity.RepositoryId),
                Matches(issue, project.Intake, accountId));
            if (result.TryGetValue(issue.Id, out var previous) && previous.Revision != observed.Revision)
            {
                throw new InvalidDataException("The repository provider returned conflicting revisions of an Issue. Refresh again.");
            }

            result[issue.Id] = observed;
        }

        return result.Values.OrderByDescending(item => item.Issue.Number).ToArray();
    }

    private static string Id(long id)
    {
        return id.ToString(CultureInfo.InvariantCulture);
    }
}