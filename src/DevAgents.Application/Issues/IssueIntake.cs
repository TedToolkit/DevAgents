// -----------------------------------------------------------------------
// <copyright file="IssueIntake.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Issues;

public static class IssueIntake
{
    /// <summary>Provider activity such as linking a PR can advance UpdatedAt without editing the Issue.
    /// Compare the complete snapshot, including fields outside the revision hash.</summary>
    internal static bool OnlyTimestampAdvanced(ObservedIssue previous, ObservedIssue current)
    {
        if (current.Issue.UpdatedAt <= previous.Issue.UpdatedAt)
        {
            return false;
        }

        var normalized = current.Issue with { UpdatedAt = previous.Issue.UpdatedAt, };
        var metadata = IssueDefinitionJsonContext.Default.NativeIssue;
        return JsonSerializer.SerializeToUtf8Bytes(normalized, metadata).AsSpan()
            .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(previous.Issue, metadata));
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

    public static IReadOnlyList<ObservedIssue> Observe(IEnumerable<NativeIssue> issues, ProjectRegistration project)
    {
        ArgumentNullException.ThrowIfNull(issues);
        ArgumentNullException.ThrowIfNull(project);
        var result = new Dictionary<long, ObservedIssue>();
        foreach (var issue in issues)
        {
            var observed = new ObservedIssue(issue, Revision(issue, project.Identity.RepositoryId),
                issue.IsOpen);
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