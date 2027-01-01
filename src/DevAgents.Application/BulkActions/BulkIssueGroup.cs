// -----------------------------------------------------------------------
// <copyright file="BulkIssueGroup.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.BulkActions;

internal sealed class BulkIssueGroup(BulkOperation operation, IReadOnlyList<BulkActionDecision> items,
    TaskPreparationGranularity granularity = TaskPreparationGranularity.Auto)
{
    private readonly Dictionary<long, BulkActionDecision> _original = items.ToDictionary(item => item.Target.Issue!.Id);

    internal TaskCompletionSource<IReadOnlyList<TaskPreparation>> Completion { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal Dictionary<long, string> Skipped { get; } = [];

    internal TaskIssueSelection[] Revalidate(IReadOnlyList<TaskIssueSelection> selection, IReadOnlyList<ObservedIssue> issues,
        IssueSyncState state, string defaultBranch)
    {
        var current = issues.ToDictionary(issue => issue.Issue.Id);
        var ready = new List<TaskIssueSelection>();
        foreach (var source in selection)
        {
            var original = _original[source.IssueId];
            if (!current.TryGetValue(source.IssueId, out var observed))
            {
                Skipped[source.IssueId] = BulkReason.UNAVAILABLE;
                continue;
            }

            var latest = original.Target with
            {
                Issue = observed.Issue,
                IssueRevision = observed.Revision,
                DefaultBranch = defaultBranch,
                SyncState = state,
            };
            if (BulkActionService.RecheckEligibility(operation, original, latest).Reason is { } reason)
            {
                Skipped[source.IssueId] = reason;
                continue;
            }

            ready.Add(source);
        }

        if (granularity == TaskPreparationGranularity.MergeIntoOne && ready.Count != selection.Count)
        {
            foreach (var source in ready)
            {
                Skipped[source.IssueId] = BulkReason.CHANGED;
            }

            return Array.Empty<TaskIssueSelection>();
        }

        return ready.ToArray();
    }
}