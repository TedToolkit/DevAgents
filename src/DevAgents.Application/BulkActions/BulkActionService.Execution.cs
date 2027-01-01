// -----------------------------------------------------------------------
// <copyright file="BulkActionService.Execution.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.BulkActions;

public sealed partial class BulkActionService
{
    private readonly HashSet<TargetKey> _pending = [];

    private readonly record struct TargetKey(BulkTargetKind Kind, Guid? State, RepositoryIdentity Project, long Id);

    private static TargetKey Identity(BulkActionTarget target)
    {
        return new(target.Kind, target.ProjectStateId, target.Project,
            target.EntityId ?? target.Issue?.Id ?? target.PullRequest?.Id ?? target.Number);
    }

    internal Task<IReadOnlyList<BulkActionItemResult>> ExecuteAsync(
        BulkActionPreview preview, bool confirmed,
        Func<BulkActionTarget, CancellationToken, Task<BulkActionTarget>> refresh,
        Func<BulkOperation, IReadOnlyList<BulkActionDecision>, CancellationToken, Task<IReadOnlyList<BulkActionItemResult>>> dispatch,
        IProgress<BulkActionProgress>? progress, in CancellationToken cancellationToken)
    {
        return ExecuteCoreAsync(preview, confirmed, refresh, dispatch, progress, TaskPreparationGranularity.Auto,
            cancellationToken);
    }

    private async Task<IReadOnlyList<BulkActionItemResult>> ExecuteCoreAsync(
        BulkActionPreview preview, bool confirmed,
        Func<BulkActionTarget, CancellationToken, Task<BulkActionTarget>> refresh,
        Func<BulkOperation, IReadOnlyList<BulkActionDecision>, CancellationToken, Task<IReadOnlyList<BulkActionItemResult>>> dispatch,
        IProgress<BulkActionProgress>? progress, TaskPreparationGranularity granularity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(refresh);
        ArgumentNullException.ThrowIfNull(dispatch);
        var operation = preview.Operation;
        var selection = preview.Items.DistinctBy(item => Identity(item.Target)).ToArray();
        var reserved = new HashSet<TargetKey>();
        var results = new List<BulkActionItemResult>(selection.Length);
        var totals = new BulkActionProgress(operation, selection.Length, 0, 0, 0);

        void Record(BulkActionItemResult result)
        {
            results.Add(result);
            totals = result.Outcome switch
            {
                BulkActionOutcome.Succeeded => totals with { Succeeded = totals.Succeeded + 1, },
                BulkActionOutcome.Skipped => totals with { Skipped = totals.Skipped + 1, },
                _ => totals with { Failed = totals.Failed + 1, },
            };
            progress?.Report(totals);
        }

        var declined = !confirmed && (preview.RequiresConfirmation || RequiresConfirmation(operation));
        try
        {
            if (!declined && preview.IsEnabled)
            {
                lock (_pending)
                {
                    foreach (var item in selection.Where(item => item.IsEligible))
                    {
                        var key = Identity(item.Target);
                        if (_pending.Add(key))
                        {
                            reserved.Add(key);
                        }
                    }
                }
            }

            // Workflow entry points may do local work before their first asynchronous wait.
            await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            var groups = selection.GroupBy(item => (IssueGroupKey(item),
                Single: item.Target.Kind == BulkTargetKind.Issue ? default : Identity(item.Target)));
            foreach (var group in groups)
            {
                var ready = new List<BulkActionDecision>();
                foreach (var item in group)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var target = item.Target;
                    if (!reserved.Contains(Identity(target)))
                    {
                        var reason = declined ? BulkReason.DECLINED : preview.DisabledReason ?? BulkReason.PENDING;
                        Record(new(target, BulkActionOutcome.Skipped, item.Reason ?? reason));
                        continue;
                    }

                    BulkActionDecision current;
                    try
                    {
                        var latest = await refresh(target, cancellationToken).ConfigureAwait(false);
                        current = RecheckEligibility(operation, item, latest);
                    }
                    catch (Exception error) when (!cancellationToken.IsCancellationRequested)
                    {
                        Record(Failure(target, error));
                        continue;
                    }

                    if (current.IsEligible)
                    {
                        ready.Add(current);
                    }
                    else
                    {
                        Record(new(target, BulkActionOutcome.Skipped, current.Reason));
                    }
                }

                if (ready.Count == 0)
                {
                    continue;
                }

                if (ready[0].Target.Kind == BulkTargetKind.Issue && ready.Count != group.Count()
                    && (granularity == TaskPreparationGranularity.MergeIntoOne
                        || ready[0].Target.Granularity == TaskPreparationGranularity.MergeIntoOne))
                {
                    var reason = group.Any(item => item.Target.IsPreparing) ? BulkReason.PREPARING : BulkReason.CHANGED;
                    foreach (var item in ready)
                    {
                        Record(new(item.Target, BulkActionOutcome.Skipped, reason));
                    }

                    continue;
                }

                Dictionary<TargetKey, BulkActionItemResult> outcomes;
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var response = await dispatch(operation, ready, cancellationToken).ConfigureAwait(false);
                    outcomes = response.ToDictionary(result => Identity(result.Target));
                }
                catch (Exception error) when (!cancellationToken.IsCancellationRequested)
                {
                    foreach (var item in ready)
                    {
                        Record(Failure(item.Target, error));
                    }

                    continue;
                }

                foreach (var item in ready)
                {
                    Record(outcomes.TryGetValue(Identity(item.Target), out var result)
                        ? result
                        : new(item.Target, BulkActionOutcome.Failed, BulkReason.NO_RESULT));
                }
            }

            return results;
        }
        finally
        {
            lock (_pending)
            {
                _pending.ExceptWith(reserved);
            }
        }
    }

    internal static BulkActionDecision RecheckEligibility(BulkOperation operation, BulkActionDecision original, BulkActionTarget latest)
    {
        var target = original.Target;
        var current = Decide(operation, latest);
        if (Identity(latest) != Identity(target) || latest.Number != target.Number
            || latest.WorkspaceRoot != target.WorkspaceRoot || latest.IssueRevision != target.IssueRevision
            || current.EffectiveTargetBranch != original.EffectiveTargetBranch)
        {
            return original with { Reason = BulkReason.CHANGED, };
        }

        return current;
    }

    private static BulkActionItemResult Failure(BulkActionTarget target, Exception error)
    {
        var reason = error switch
        {
            UnauthorizedAccessException => BulkReason.UNAUTHORIZED,
            KeyNotFoundException => BulkReason.UNAVAILABLE,
            _ => null,
        };
        return reason is null
            ? new(target, BulkActionOutcome.Failed, string.IsNullOrWhiteSpace(error.Message) ? BulkReason.FAILED : error.Message)
            : new(target, BulkActionOutcome.Skipped, reason);
    }
}