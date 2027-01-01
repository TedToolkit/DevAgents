// -----------------------------------------------------------------------
// <copyright file="BulkActionService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.BulkActions;

[Singleton<IBulkActionService>]
public sealed partial class BulkActionService : IBulkActionService
{
    public IReadOnlyList<BulkActionPreview> Preview(IReadOnlyList<BulkActionTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        if (targets.Count == 0)
        {
            return [];
        }

        var kind = targets[0].Kind;
        if (targets.Any(target => target.Kind != kind))
        {
            throw new ArgumentException("Select targets from a single list.", nameof(targets));
        }

        var selection = targets.DistinctBy(Identity).ToArray();
        if (kind == BulkTargetKind.Issue)
        {
            var prepare = CreatePreview(BulkOperation.IssuePrepareOnly, selection);
            return [prepare, prepare with { Operation = BulkOperation.IssuePrepareAndQueue, },];
        }

        BulkOperation[] operations = kind switch
        {
            BulkTargetKind.Task =>
            [
                BulkOperation.TaskStartOrQueue,
                BulkOperation.TaskPause,
                BulkOperation.TaskValidate,
                BulkOperation.TaskCancel,
            ],
            BulkTargetKind.Review =>
            [
                BulkOperation.ReviewStart,
                BulkOperation.ReviewPause,
                BulkOperation.ReviewSyncSnapshot,
                BulkOperation.ReviewCancel,
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(targets)),
        };

        return operations.Select(operation => CreatePreview(operation, selection)).ToArray();
    }

    private static BulkActionPreview CreatePreview(BulkOperation operation, BulkActionTarget[] selection)
    {
        var items = Array.ConvertAll(selection, target => Decide(operation, target));
        if (selection[0] is { Kind: BulkTargetKind.Issue, Granularity: TaskPreparationGranularity.MergeIntoOne, })
        {
            var blocked = items.Where(item => !item.IsEligible).GroupBy(IssueGroupKey)
                .ToDictionary(group => group.Key, group => group.Any(item => item.Target.IsPreparing)
                    ? BulkReason.PREPARING : BulkReason.CHANGED);
            for (var index = 0; index < items.Length; index++)
            {
                if (items[index].IsEligible && blocked.TryGetValue(IssueGroupKey(items[index]), out var reason))
                {
                    items[index] = items[index] with { Reason = reason, };
                }
            }
        }

        var eligible = items.Count(item => item.IsEligible);
        return new(
            operation,
            Array.AsReadOnly(items),
            eligible,
            RequiresConfirmation(operation),
            eligible == 0 ? items[0].Reason : null);
    }

    private static (string? Root, Guid? State, RepositoryIdentity Project, string? Branch) IssueGroupKey(BulkActionDecision item)
    {
        return (item.Target.WorkspaceRoot, item.Target.ProjectStateId, item.Project, item.EffectiveTargetBranch);
    }

    private static bool RequiresConfirmation(BulkOperation operation)
    {
        return operation is BulkOperation.TaskCancel or BulkOperation.ReviewCancel;
    }
}