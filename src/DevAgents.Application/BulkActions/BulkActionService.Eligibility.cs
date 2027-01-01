// -----------------------------------------------------------------------
// <copyright file="BulkActionService.Eligibility.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;

namespace DevAgents.Application.BulkActions;

public sealed partial class BulkActionService
{
    private static BulkActionDecision Decide(BulkOperation operation, BulkActionTarget target)
    {
        string? branch = null;
        string? diagnostic = null;
        if (target.Kind == BulkTargetKind.Issue)
        {
            if (target.Issue is { } issue)
            {
                var resolved = IssueTargetBranch.Resolve(issue, target.DefaultBranch ?? "");
                branch = resolved.Branch;
                diagnostic = resolved.Diagnostic;
            }
            else
            {
                branch = string.IsNullOrWhiteSpace(target.TargetBranch) ? target.DefaultBranch : target.TargetBranch.Trim();
            }
        }

        var reason = target.Kind switch
        {
            _ when target.Number <= 0 => BulkReason.UNAVAILABLE,
            BulkTargetKind.Issue when operation is not (BulkOperation.IssuePrepareOnly or BulkOperation.IssuePrepareAndQueue)
                => BulkReason.STATE,
            BulkTargetKind.Issue when target.IsStartupPreview => BulkReason.LOADING,
            BulkTargetKind.Issue when target.IsPreparing => BulkReason.PREPARING,
            BulkTargetKind.Issue when target.HasTaskCoverage => BulkReason.COVERED,
            BulkTargetKind.Issue when target.Issue is null && (target.EntityId is not null || target.ProjectStateId is not null)
                => BulkReason.UNAVAILABLE,
            BulkTargetKind.Issue when target.Issue is { } source && (source.Number != target.Number
                || source.Id != Identity(target).Id || string.IsNullOrWhiteSpace(target.IssueRevision)) => BulkReason.UNAVAILABLE,
            BulkTargetKind.Issue when !target.IsSample && target.Issue is { IsOpen: false, } => BulkReason.CLOSED,
            BulkTargetKind.Issue when !target.IsSample && target.SyncState != IssueSyncState.Fresh => BulkReason.REFRESH,
            BulkTargetKind.Issue when diagnostic is not null || string.IsNullOrWhiteSpace(branch) => BulkReason.BRANCH,
            BulkTargetKind.Issue => null,
            BulkTargetKind.Task when target.TaskStatus is { } status => TaskReason(operation, target, status),
            BulkTargetKind.Review when target.ReviewStatus is { } status => ReviewReason(operation, status),
            _ => BulkReason.UNAVAILABLE,
        };

        return new(target, reason, branch);
    }

    private static string? TaskReason(BulkOperation operation, BulkActionTarget target, TaskDisplayStatus status)
    {
        if (operation == BulkOperation.TaskStartOrQueue)
        {
            if (target.HasConfirmationItems)
            {
                return BulkReason.CONFIRMATION;
            }

            if (target.HasCancelledPrerequisites)
            {
                return BulkReason.PREREQUISITES;
            }
        }

        var allowed = operation switch
        {
            BulkOperation.TaskStartOrQueue => TaskTransitions.CanControl(status, TaskControlAction.Start),
            BulkOperation.TaskPause => TaskTransitions.CanControl(status, TaskControlAction.Pause),
            BulkOperation.TaskCancel => TaskTransitions.CanControl(status, TaskControlAction.Cancel),
            BulkOperation.TaskValidate => status is not (TaskDisplayStatus.Cancelled or TaskDisplayStatus.Done),
            _ => false,
        };

        return allowed ? null : BulkReason.STATE;
    }

    private static string? ReviewReason(BulkOperation operation, ReviewExecutionStatus status)
    {
        var allowed = operation switch
        {
            BulkOperation.ReviewStart => ReviewTransitions.StartTrigger(status) is not null,
            BulkOperation.ReviewPause => ReviewTransitions.Allows(status, LifecycleTrigger.Pause),
            BulkOperation.ReviewCancel => ReviewTransitions.Allows(status, LifecycleTrigger.Cancel),
            BulkOperation.ReviewSyncSnapshot => status is not (ReviewExecutionStatus.Queued or ReviewExecutionStatus.Running),
            _ => false,
        };

        return allowed ? null : BulkReason.STATE;
    }
}