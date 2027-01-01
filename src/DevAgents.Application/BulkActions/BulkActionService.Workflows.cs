// -----------------------------------------------------------------------
// <copyright file="BulkActionService.Workflows.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Reviews;
using DevAgents.Application.Tasks;

namespace DevAgents.Application.BulkActions;

public sealed partial class BulkActionService
{
    public Task<IReadOnlyList<BulkActionItemResult>> ExecuteAsync(
        BulkActionPreview preview, bool confirmed, ITaskService tasks, IReviewWorkflowService reviews,
        TaskPreparationGranularity granularity, IProgress<BulkActionProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(reviews);
        return ExecuteCoreAsync(preview, confirmed,
            (target, token) => RefreshAsync(target, tasks, reviews, token),
            (operation, items, token) => DispatchAsync(operation, items, tasks, reviews, granularity, token),
            progress, granularity, cancellationToken);
    }

    private static async Task<BulkActionTarget> RefreshAsync(BulkActionTarget target, ITaskService tasks,
        IReviewWorkflowService reviews, CancellationToken cancellationToken)
    {
        if (target.Kind == BulkTargetKind.Review)
        {
            var request = target.PullRequest;
            if (request is null || request.Number != target.Number || request.Id != Identity(target).Id)
            {
                throw new KeyNotFoundException("The selected pull request is unavailable.");
            }

            if (reviews is not ReviewWorkflowService workflow)
            {
                throw new KeyNotFoundException("The Review workspace cannot be verified.");
            }

            var state = await workflow.InWorkspaceAsync(target,
                () => workflow.ReadStateAsync(target.Project, request, cancellationToken), cancellationToken).ConfigureAwait(false);
            if (state.Project != target.Project || state.NativePullRequestId != request.Id)
            {
                throw new KeyNotFoundException("The review changed ownership.");
            }

            return target with { ReviewStatus = state.ExecutionStatus, };
        }

        if (target.Kind == BulkTargetKind.Issue)
        {
            if (target.Issue is null)
            {
                throw new KeyNotFoundException("The selected issue is unavailable.");
            }

            // The preparation workflow rechecks the whole group against one provider snapshot.
            return target;
        }

        if (target.WorkspaceRoot is not { } root || target.ProjectStateId is not { } stateId)
        {
            throw new KeyNotFoundException("The task workspace is unavailable.");
        }

        var view = await tasks.ReadLocalInWorkspaceAsync(root, stateId, target.Project, cancellationToken).ConfigureAwait(false);
        var all = view.Tasks.Select(row => row.Task).ToArray();
        var task = all.SingleOrDefault(row => row.Id == target.Number && row.Id == Identity(target).Id)
            ?? throw new KeyNotFoundException("The task is no longer available.");
        return target with
        {
            TaskStatus = TaskStatusSnapshot.Resolve(task, all),
            HasConfirmationItems = task.Current.ConfirmationItems is { Count: > 0, },
            HasCancelledPrerequisites = task.Current.Prerequisites.Any(p => all.Any(other =>
                other.Id == p.TaskId && other.LastControlAction == TaskControlAction.Cancel)),
        };
    }

    private static async Task<IReadOnlyList<BulkActionItemResult>> DispatchAsync(BulkOperation operation,
        IReadOnlyList<BulkActionDecision> items, ITaskService tasks, IReviewWorkflowService reviews,
        TaskPreparationGranularity granularity, CancellationToken cancellationToken)
    {
        var target = items[0].Target;
        if (operation is BulkOperation.IssuePrepareOnly or BulkOperation.IssuePrepareAndQueue)
        {
            var selection = items.Select(i => new TaskIssueSelection(i.Target.Issue!.Id, i.Target.IssueRevision!)).ToArray();
            var queue = operation == BulkOperation.IssuePrepareAndQueue;
            if (tasks is TaskPreparationService service)
            {
                var group = new BulkIssueGroup(operation, items, granularity);
                IReadOnlyList<TaskPreparation> prepared;
                try
                {
                    prepared = await service.PrepareBulkAsync(target, selection, queue, granularity, group, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception error) when (group.Skipped.Count > 0 && !cancellationToken.IsCancellationRequested)
                {
                    return items.Select(item => group.Skipped.TryGetValue(item.Target.Issue!.Id, out var reason)
                        ? new BulkActionItemResult(item.Target, BulkActionOutcome.Skipped, reason)
                        : Failure(item.Target, error)).ToArray();
                }

                return items.Select(item => group.Skipped.TryGetValue(item.Target.Issue!.Id, out var reason)
                    ? new BulkActionItemResult(item.Target, BulkActionOutcome.Skipped, reason)
                    : PreparationResult(item.Target, prepared)).ToArray();
            }

            var preparations = target.WorkspaceRoot is { } root && target.ProjectStateId is { } stateId
                ? await tasks.PrepareGroupedInWorkspaceAsync(root, stateId, target.Project, selection, queue,
                    granularity, cancellationToken).ConfigureAwait(false)
                : await tasks.PrepareGroupedAsync(target.Project, selection, queue, granularity, cancellationToken)
                    .ConfigureAwait(false);
            return items.Select(item => PreparationResult(item.Target, preparations)).ToArray();
        }

        if (target.Kind == BulkTargetKind.Review)
        {
            var request = target.PullRequest!;
            var workflow = (ReviewWorkflowService)reviews;
            await workflow.InWorkspaceAsync(target, async () => operation switch
            {
                BulkOperation.ReviewStart => await workflow.StartReviewAsync(target.Project, request, cancellationToken)
                    .ConfigureAwait(false),
                BulkOperation.ReviewPause => await workflow.PauseReviewAsync(target.Project, request, cancellationToken)
                    .ConfigureAwait(false),
                BulkOperation.ReviewCancel => await workflow.CancelReviewAsync(target.Project, request, cancellationToken)
                    .ConfigureAwait(false),
                BulkOperation.ReviewSyncSnapshot => (await workflow.SyncSnapshotRoundAsync(target.Project, request, cancellationToken)
                    .ConfigureAwait(false)).State,
                _ => throw new ArgumentOutOfRangeException(nameof(operation)),
            }, cancellationToken).ConfigureAwait(false);
        }
        else if (operation == BulkOperation.TaskValidate)
        {
            var validation = await tasks.ValidateTaskAsync(target.WorkspaceRoot!, target.ProjectStateId!.Value,
                target.Project, checked((int)target.Number), cancellationToken).ConfigureAwait(false);
            if (validation.AlreadyRunning)
            {
                return [new(target, BulkActionOutcome.Skipped, BulkReason.PENDING),];
            }

            if (!validation.IsComplete)
            {
                return [new(target, BulkActionOutcome.Failed, validation.Summary),];
            }
        }
        else
        {
            var action = operation switch
            {
                BulkOperation.TaskStartOrQueue => TaskControlAction.Start,
                BulkOperation.TaskPause => TaskControlAction.Pause,
                BulkOperation.TaskCancel => TaskControlAction.Cancel,
                _ => throw new ArgumentOutOfRangeException(nameof(operation)),
            };
            await tasks.ControlInWorkspaceAsync(target.WorkspaceRoot!, target.ProjectStateId!.Value, target.Project,
                checked((int)target.Number), action, cancellationToken).ConfigureAwait(false);
        }

        return [new(target, BulkActionOutcome.Succeeded, null),];
    }

    private static BulkActionItemResult PreparationResult(BulkActionTarget target, IReadOnlyList<TaskPreparation> preparations)
    {
        var preparation = preparations.FirstOrDefault(p => p.Sources.Any(source =>
            source.IssueId == target.Issue!.Id && source.Revision == target.IssueRevision));
        return preparation?.Status switch
        {
            PreparationStatus.Prepared or PreparationStatus.Preparing => new(target, BulkActionOutcome.Succeeded, null),
            PreparationStatus.Failed or PreparationStatus.Interrupted =>
                new(target, BulkActionOutcome.Failed, preparation.Diagnostic ?? BulkReason.FAILED),
            _ => new(target, BulkActionOutcome.Skipped, preparation?.Diagnostic ?? BulkReason.NO_RESULT),
        };
    }
}