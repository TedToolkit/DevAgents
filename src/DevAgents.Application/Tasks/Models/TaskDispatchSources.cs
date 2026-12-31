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
        var metadata = IssueDefinitionJsonContext.Default.NativeIssue;
        return JsonSerializer.SerializeToUtf8Bytes(normalized, metadata).AsSpan()
            .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(previous.Issue, metadata)) ? previous : null;
    }
}