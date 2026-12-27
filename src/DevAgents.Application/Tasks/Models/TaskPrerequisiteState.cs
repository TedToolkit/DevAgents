// -----------------------------------------------------------------------
// <copyright file="TaskPrerequisiteState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

internal sealed record TaskPrerequisiteState(
    IReadOnlyList<int> CancelledPrerequisiteIds,
    bool HasPendingPrerequisites)
{
    public bool HasCancelledPrerequisites
    {
        get
        {
            return CancelledPrerequisiteIds.Count > 0;
        }
    }

    public bool HasBlockingPrerequisites
    {
        get
        {
            return HasCancelledPrerequisites || HasPendingPrerequisites;
        }
    }

    public static TaskPrerequisiteState Evaluate(PreparedTask task, IReadOnlyList<PreparedTask> allTasks)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(allTasks);

        if (task.Current.Prerequisites.Count == 0)
        {
            return new([], false);
        }

        var byId = allTasks.ToDictionary(item => item.Id);
        var cancelledIds = new List<int>();
        var hasPending = false;
        foreach (var prerequisite in task.Current.Prerequisites)
        {
            if (prerequisite.TaskId is { } depId)
            {
                if (!byId.TryGetValue(depId, out var dependency))
                {
                    hasPending = true;
                }
                else if (dependency.LastControlAction == TaskControlAction.Cancel)
                {
                    if (!cancelledIds.Contains(depId))
                    {
                        cancelledIds.Add(depId);
                    }
                }
                else if (!dependency.IsDone)
                {
                    hasPending = true;
                }
            }
            else
            {
                hasPending = true;
            }
        }

        return new(cancelledIds, hasPending);
    }

    public string? FormatCancelledBlocker()
    {
        if (CancelledPrerequisiteIds.Count == 0)
        {
            return null;
        }

        if (CancelledPrerequisiteIds.Count == 1)
        {
            return string.Create(CultureInfo.InvariantCulture,
                $"Prerequisite &{CancelledPrerequisiteIds[0]} was cancelled. Update dependencies and validate before starting.");
        }

        var refs = string.Join(", ", CancelledPrerequisiteIds.Select(id => string.Create(CultureInfo.InvariantCulture, $"&{id}")));
        return string.Create(CultureInfo.InvariantCulture,
            $"Prerequisites {refs} were cancelled. Update dependencies and validate before starting.");
    }

    public TaskConfirmationItem[] BuildCancelledConfirmationItems()
    {
        return CancelledPrerequisiteIds
            .Select(id => new TaskConfirmationItem(
                string.Create(CultureInfo.InvariantCulture, $"Prerequisite &{id} was cancelled."),
                "Remove or replace the cancelled dependency in Related work, then run Validate before starting.",
                nameof(TaskDefinition.Prerequisites)))
            .ToArray();
    }
}