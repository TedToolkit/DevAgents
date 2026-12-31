// -----------------------------------------------------------------------
// <copyright file="WorkSummary.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Models;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Constructed by AddImGuiDesktop through DI.")]
internal sealed class WorkSummary(WorkspaceModel model, Navigation nav)
{
    private readonly Dictionary<TaskOverview, TaskDisplayStatus> _tasks = new(ReferenceEqualityComparer.Instance);

    private long _version = -1;

    private Location? _location;

    public StatusFilter<TaskDisplayStatus> Tasks { get; } = new(
        [
            TaskDisplayStatus.NeedsInput, TaskDisplayStatus.NeedsConfirmation, TaskDisplayStatus.Failed,
            TaskDisplayStatus.Blocked, TaskDisplayStatus.Delivering, TaskDisplayStatus.Running,
            TaskDisplayStatus.Queued, TaskDisplayStatus.Backlog, TaskDisplayStatus.Paused,
            TaskDisplayStatus.Done, TaskDisplayStatus.Cancelled,
        ], status => status is TaskDisplayStatus.Done or TaskDisplayStatus.Cancelled);

    public StatusFilter<ReviewExecutionStatus> Reviews { get; } = new(
        [
            ReviewExecutionStatus.Running, ReviewExecutionStatus.Queued, ReviewExecutionStatus.ReadyForTriage,
            ReviewExecutionStatus.Publishing, ReviewExecutionStatus.Paused, ReviewExecutionStatus.Failed,
            ReviewExecutionStatus.Idle, ReviewExecutionStatus.Published, ReviewExecutionStatus.Cancelled,
        ], status => status is ReviewExecutionStatus.Published or ReviewExecutionStatus.Cancelled, null);

    public TaskDisplayStatus Status(TaskOverview task)
    {
        return _tasks.TryGetValue(task, out var status) ? status : TaskStatusResolver.Resolve(task);
    }

    public void Update()
    {
        if (_version == model.DataVersion && _location == nav.Current)
        {
            return;
        }

        _version = model.DataVersion;
        _location = nav.Current;
        _tasks.Clear();
        Tasks.ResetCounts();
        Reviews.ResetCounts();
        foreach (var entry in model.VisibleProjects())
        {
            if (entry.Tasks is { } view)
            {
                var siblings = model.Selected is null ? view.Tasks.Select(t => t.Task).ToArray() : null;
                foreach (var item in view.Tasks)
                {
                    var status = siblings is null || item.IsRunning
                        ? TaskStatusResolver.Resolve(item) : TaskStatusSnapshot.Resolve(item.Task, siblings);
                    _tasks.Add(item, status);
                    Tasks.CountItem(status);
                }
            }

            foreach (var row in entry.Project.Reviews?.Reviews ?? [])
            {
                Reviews.CountItem(entry.ReviewStatus(row.PullRequest.Number));
            }
        }
    }
}