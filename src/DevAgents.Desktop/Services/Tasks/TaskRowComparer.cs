// -----------------------------------------------------------------------
// <copyright file="TaskRowComparer.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.Services;

internal static class TaskRowComparer
{
    internal static bool SameDisplay(AggregateTaskItem first, AggregateTaskItem second)
    {
        return first.Selection == second.Selection && first.ProjectPath == second.ProjectPath
            && first.ProjectName == second.ProjectName && first.FullName == second.FullName && first.IsRunning == second.IsRunning
            && (ReferenceEquals(first.Task, second.Task) || AreTasksEquivalent(first.Task, second.Task));
    }

    internal static bool SamePreparation(TaskPreparationItem left, TaskPreparationItem right)
    {
        var type = ProjectContentJsonContext.Default.TaskPreparationItem;
        return JsonSerializer.SerializeToUtf8Bytes(left, type).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(right, type));
    }

    internal static bool SameOverview(TaskOverview old, TaskOverview current)
    {
        if (old.Status != current.Status
            || old.CanQueue != current.CanQueue
            || old.CanPause != current.CanPause
            || old.CanCancel != current.CanCancel
            || old.IsSample != current.IsSample
            || old.IsRunning != current.IsRunning
            || !string.Equals(old.Blocker, current.Blocker, StringComparison.Ordinal))
        {
            return false;
        }

        return AreTasksEquivalent(old.Task, current.Task);
    }

    private static bool AreTasksEquivalent(PreparedTask a, PreparedTask b)
    {
        if (a.Id != b.Id
            || a.PreviewNumber != b.PreviewNumber
            || a.QueueOrder != b.QueueOrder
            || a.LastControlAction != b.LastControlAction
            || a.IsDone != b.IsDone
            || a.IsArchived != b.IsArchived
            || a.Revisions.Count != b.Revisions.Count
            || (a.ControlHistory?.Count ?? 0) != (b.ControlHistory?.Count ?? 0)
            || a.Current.Revision != b.Current.Revision
            || !string.Equals(a.Current.Title, b.Current.Title, StringComparison.Ordinal)
            || !string.Equals(a.Current.TargetBranch, b.Current.TargetBranch, StringComparison.Ordinal)
            || (a.Current.ConfirmationItems?.Count ?? 0) != (b.Current.ConfirmationItems?.Count ?? 0)
            || !AreDeliveriesEquivalent(a.Delivery, b.Delivery))
        {
            return false;
        }

        var wra = a.WorkflowRevisions;
        var wrb = b.WorkflowRevisions;
        if ((wra?.Count ?? 0) != (wrb?.Count ?? 0))
        {
            return false;
        }

        if (wra is not { Count: > 0, })
        {
            return true;
        }

        var wa = wra[^1];
        var wb = wrb![^1];
        return wa.Revision == wb.Revision
            && wa.DefinitionRevision == wb.DefinitionRevision
            && ProjectRows.Same(wa.Stages, wb.Stages, AreStagesEquivalent)
            && ProjectRows.Same(wa.Slices, wb.Slices, static (left, right) =>
                left.Id == right.Id && ProjectRows.Same(left.Stages, right.Stages, AreStagesEquivalent));
    }

    private static bool AreDeliveriesEquivalent(TaskDeliveryRecord? a, TaskDeliveryRecord? b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        if (a is null || b is null)
        {
            return false;
        }

        return a.ApprovalRequestId == b.ApprovalRequestId
            && a.FeedbackImages?.Count == b.FeedbackImages?.Count
            && a.QueuedNotes.SequenceEqual(b.QueuedNotes)
            && string.Equals(a.PendingFeedback, b.PendingFeedback, StringComparison.Ordinal)
            && a.Artifacts?.BundleId == b.Artifacts?.BundleId
            && a.PullRequestNumber == b.PullRequestNumber
            && a.IsDraft == b.IsDraft
            && string.Equals(a.State, b.State, StringComparison.Ordinal)
            && string.Equals(a.DeliveryPhase, b.DeliveryPhase, StringComparison.Ordinal)
            && string.Equals(a.StatusMessage, b.StatusMessage, StringComparison.Ordinal);
    }

    private static bool AreStagesEquivalent(TaskWorkflowStage a, TaskWorkflowStage b)
    {
        if (a.Id != b.Id || a.Kind != b.Kind || a.Attempts.Count != b.Attempts.Count)
        {
            return false;
        }

        if (a.Attempts.Count == 0)
        {
            return true;
        }

        var la = a.Attempts[^1];
        var lb = b.Attempts[^1];
        return la.Number == lb.Number
            && la.State == lb.State
            && la.FinishedAt == lb.FinishedAt
            && string.Equals(la.Summary, lb.Summary, StringComparison.Ordinal);
    }
}