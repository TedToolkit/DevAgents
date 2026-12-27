// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowGroup.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class TaskWorkflowGroup(int id, string title, string description, IReadOnlyList<TaskWorkflowStageItem> stages)
    : ObservableObject
{
    public int Id { get; } = id;

    public string Title { get; } = title;

    public string Description { get; } = description;

    public IReadOnlyList<TaskWorkflowStageItem> Stages { get; } = stages;

    public string DurationText { get; private set; } = TaskWorkflowDurationConverter.Format(
        TaskWorkflowDurationConverter.Total(stages.Select(item => item.RecordedDuration)));

    [ObservableProperty]
    public partial bool IsExpanded { get; set; } = true;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    internal void RefreshLiveDuration()
    {
        var updated = false;
        foreach (var stage in Stages)
        {
            if (!stage.HasRunningAttempt)
            {
                continue;
            }

            stage.RefreshLiveDuration();
            updated = true;
        }

        if (!updated)
        {
            return;
        }

        DurationText = TaskWorkflowDurationConverter.Format(
            TaskWorkflowDurationConverter.Total(Stages.Select(item => item.RecordedDuration)));
        OnPropertyChanged(nameof(DurationText));
    }
}