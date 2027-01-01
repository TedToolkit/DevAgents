// -----------------------------------------------------------------------
// <copyright file="TaskDispatchSources.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;

namespace DevAgents.Application.Tasks;

internal sealed record TaskDispatchSources(IReadOnlyList<ObservedIssue> Snapshots, IReadOnlyList<long>? AssignedNumbers,
    Guid? PreparedConnectionId, ProjectRegistration Registration)
{
    public static TaskDispatchSources Create(PreparedTask task, TaskProjectData data, ProjectRegistration registration)
    {
        // Split tasks can share a source. Only trust receipts from this preparation and the same frozen revision.
        var preparations = data.Preparations.Where(item => item.TaskIds.Contains(task.Id)).ToArray();
        if (preparations is not [var preparation,] || preparation.ConnectionId != registration.ConnectionId)
        {
            return new(data.IssueSnapshots, null, null, registration);
        }

        var assigned = new HashSet<long>();
        foreach (var sibling in data.Tasks.Where(item => preparation.TaskIds.Contains(item.Id)))
        {
            if (sibling.Delivery?.AssignedSourceIssueIds is not { Count: > 0, } receipts)
            {
                continue;
            }

            foreach (var source in data.IssueSnapshots.Where(item => receipts.Contains(item.Issue.Number)))
            {
                if (preparation.Sources.Contains(source.Reference)
                    && sibling.Current.Sources.Any(item => item.Source == source.Reference)
                    && task.Current.Sources.Any(item => item.Source == source.Reference))
                {
                    assigned.Add(source.Issue.Number);
                }
            }
        }

        return new(data.IssueSnapshots, assigned.ToArray(), preparation.ConnectionId, registration);
    }

    public ObservedIssue? Match(TaskIssueSelection selection, ObservedIssue current)
    {
        var previous = Snapshots.SingleOrDefault(item => item.Reference == selection);
        if (previous is null || current.Issue.UpdatedAt < previous.Issue.UpdatedAt)
        {
            return null;
        }

        // Linking a PR can advance UpdatedAt. Draft creation can also add our account as an assignee.
        var normalized = current.Issue with { UpdatedAt = previous.Issue.UpdatedAt, };
        var account = Registration.ConnectionAccountId;
        if (PreparedConnectionId == Registration.ConnectionId && account is > 0
            && AssignedNumbers?.Contains(previous.Issue.Number) == true
            && previous.Issue.Assignees.All(item => item.Id != account)
            && normalized.Assignees.Count(item => item.Id == account) == 1)
        {
            normalized = normalized with { Assignees = normalized.Assignees.Where(item => item.Id != account).ToArray(), };
        }

        // Check the complete snapshot, including author, relationships and fields outside the revision hash.
        return Canonical(normalized).AsSpan().SequenceEqual(Canonical(previous.Issue)) ? previous : null;
    }

    private static byte[] Canonical(NativeIssue issue)
    {
        return JsonSerializer.SerializeToUtf8Bytes(issue with
        {
            Labels = issue.Labels.OrderBy(item => item.Id).ToArray(),
            Assignees = issue.Assignees.OrderBy(item => item.Id).ToArray(),
        }, IssueDefinitionJsonContext.Default.NativeIssue);
    }
}