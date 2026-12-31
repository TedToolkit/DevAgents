// -----------------------------------------------------------------------
// <copyright file="TaskStatusResolver.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Models;

/// <summary>Maps live task overview flags before falling back to the shared queued status.</summary>
internal static class TaskStatusResolver
{
    internal static TaskDisplayStatus Resolve(TaskOverview overview)
    {
        return overview.Status switch
        {
            PreparedTaskStatus.Cancelled => TaskDisplayStatus.Cancelled,
            PreparedTaskStatus.Done => TaskDisplayStatus.Done,
            _ when overview.Task.IsDone => TaskDisplayStatus.Done,
            PreparedTaskStatus.Paused => TaskDisplayStatus.Paused,
            _ when overview.Task.NeedsDeliveryInput => TaskDisplayStatus.NeedsInput,
            PreparedTaskStatus.Delivering => TaskDisplayStatus.Delivering,
            _ when overview.Task.IsDelivering => TaskDisplayStatus.Delivering,
            PreparedTaskStatus.Blocked when !overview.CanPause && overview.Task.Current.Prerequisites.Count > 0
                => TaskDisplayStatus.Blocked,
            _ when overview.IsRunning => TaskDisplayStatus.Running,
            PreparedTaskStatus.NeedsConfirmation => TaskDisplayStatus.NeedsConfirmation,
            PreparedTaskStatus.Backlog => TaskDisplayStatus.Backlog,
            _ when overview.Task.Current.ConfirmationItems is { Count: > 0, } => TaskDisplayStatus.NeedsConfirmation,
            _ => TaskStatusSnapshot.ResolveQueued(overview.Task),
        };
    }
}