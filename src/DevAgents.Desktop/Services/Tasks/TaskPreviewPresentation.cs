// -----------------------------------------------------------------------
// <copyright file="TaskPreviewPresentation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.Services;

internal static class TaskPreviewPresentation
{
    internal static TaskOverview Create(PreparedTask task, IReadOnlyList<PreparedTask> siblings, in Guid projectStateId,
        ITaskService? tasks)
    {
        var isSample = task.Id <= 0;
        if (task.LastControlAction == TaskControlAction.Cancel)
        {
            return new(task, PreparedTaskStatus.Cancelled, null, IsSample: isSample);
        }

        if (task.IsDone)
        {
            return new(task, PreparedTaskStatus.Done, null, IsSample: isSample);
        }

        var hasCancelledPrerequisite = task.Current.Prerequisites.Any(prereq => prereq.TaskId is { } depId
            && siblings.FirstOrDefault(item => item.Id == depId)?.LastControlAction == TaskControlAction.Cancel);
        if (hasCancelledPrerequisite)
        {
            return new(task, PreparedTaskStatus.Blocked, null, CanQueue: false, CanPause: false, CanCancel: true, IsSample: isSample);
        }

        if (task.Current.ConfirmationItems is { Count: > 0, } confirmationItems)
        {
            var summary = confirmationItems.Count == 1
                ? confirmationItems[0].Question
                : $"{confirmationItems[0].Question} (+{confirmationItems.Count - 1})";
            return new(task, PreparedTaskStatus.NeedsConfirmation, summary,
                CanQueue: false, CanPause: false, CanCancel: true, IsSample: isSample);
        }

        var isRunning = tasks?.IsTaskRunning(projectStateId, task.Id) == true;
        if (task.QueueOrder is null || task.HasUnstartedQueueEntry)
        {
            return new(task, PreparedTaskStatus.Backlog, null, CanQueue: true, CanCancel: true, IsSample: isSample, IsRunning: isRunning);
        }

        if (task.LastControlAction == TaskControlAction.Pause)
        {
            return new(task, PreparedTaskStatus.Paused, null, CanQueue: true, CanCancel: true, IsSample: isSample, IsRunning: isRunning);
        }

        var hasPendingPrerequisite = task.Current.Prerequisites.Any(prereq =>
            prereq.TaskId is not { } depId
            || siblings.FirstOrDefault(item => item.Id == depId) is not { } dep
            || !dep.IsDone);
        if (hasPendingPrerequisite)
        {
            return new(task, PreparedTaskStatus.Blocked, "Prerequisite outcomes are outstanding.",
                CanQueue: false, CanPause: false, CanCancel: true, IsSample: isSample, IsRunning: isRunning);
        }

        if (task.IsDelivering)
        {
            return new(task, PreparedTaskStatus.Delivering, task.Delivery?.StatusMessage,
                CanQueue: false, CanPause: true, CanCancel: true, IsSample: isSample, IsRunning: isRunning);
        }

        var canRetryFailed = TaskStatusPresentation.Resolve(task, siblings) == TaskDisplayStatus.Failed;
        return new(task, PreparedTaskStatus.Ready, null,
            CanQueue: canRetryFailed, CanPause: true, CanCancel: true, IsSample: isSample, IsRunning: isRunning);
    }
}