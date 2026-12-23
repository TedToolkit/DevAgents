// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.TaskControl.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TaskSelectionCountText))]
    [NotifyPropertyChangedFor(nameof(CanStartSelectedTasks))]
    [NotifyPropertyChangedFor(nameof(CanPauseSelectedTasks))]
    [NotifyPropertyChangedFor(nameof(CanCancelSelectedTasks))]
    public partial IReadOnlyList<TaskSelectionKey> TaskSelection { get; set; } = [];

    public string TaskSelectionCountText
    {
        get
        {
            return Localization.Issues.SelectionCount(TaskSelection.Count.ToString(CultureInfo.CurrentCulture));
        }
    }

    public bool CanStartSelectedTasks
    {
        get
        {
            return CanControlSelected(TaskControlAction.Start);
        }
    }

    public bool CanPauseSelectedTasks
    {
        get
        {
            return CanControlSelected(TaskControlAction.Pause);
        }
    }

    public bool CanCancelSelectedTasks
    {
        get
        {
            return CanControlSelected(TaskControlAction.Cancel);
        }
    }

    internal TaskSelectionKey? SelectionKey(object row)
    {
        if (row is AggregateTaskItem aggregate)
        {
            return aggregate.Selection;
        }

        return row is TaskOverview overview && RootDirectory is { } root && SelectedProject?.Registration is { } owner
            ? new(root, owner.ProjectStateId, owner.Identity, overview.Task.Id) : null;
    }

    internal void SetTaskChecked(object row, bool isChecked)
    {
        if (SelectionKey(row) is not { } key)
        {
            return;
        }

        var remaining = TaskSelection.Where(item => item != key);
        TaskSelection = isChecked ? remaining.Append(key).ToArray() : remaining.ToArray();
    }

    [RelayCommand]
    private void ClearTaskSelection()
    {
        TaskSelection = [];
    }

    private bool CanControlSelected(TaskControlAction action)
    {
        return _taskService is not null && !_switching && !TaskBusy && TaskSelection.Count > 0
            && TaskSelection.All(key => CanControlTask(key, action));
    }

    private bool CanControlTask(TaskSelectionKey selection, TaskControlAction action)
    {
        if (IsAggregateScope)
        {
            var task = AggregateTasks.FirstOrDefault(item => item.Selection == selection)?.Task;
            if (task is null || task.LastControlAction == TaskControlAction.Cancel)
            {
                return false;
            }

            return action switch
            {
                TaskControlAction.Start => task.QueueOrder is null || task.LastControlAction == TaskControlAction.Pause,
                TaskControlAction.Pause => task.QueueOrder is not null && task.LastControlAction != TaskControlAction.Pause,
                TaskControlAction.Cancel => true,
                _ => false,
            };
        }

        var projectTask = ProjectTasks.FirstOrDefault(item => SelectionKey(item) == selection);
        if (projectTask is null)
        {
            return false;
        }

        return action switch
        {
            TaskControlAction.Start => projectTask.CanQueue
                && (projectTask.IsSample || SelectedProject?.Issues.State == IssueSyncState.Fresh),
            TaskControlAction.Pause => projectTask.CanPause,
            TaskControlAction.Cancel => projectTask.CanCancel,
            _ => false,
        };
    }

    [RelayCommand]
    private async Task ControlSelectedTasksAsync(TaskControlAction action, CancellationToken cancellationToken)
    {
        if (!CanControlSelected(action) || _taskService is null)
        {
            return;
        }

        var selection = TaskSelection.ToArray();
        var page = _activeProjectPage;
        var authority = page?.AuthorityVersion;
        var aggregate = IsAggregateScope;
        var scope = CurrentSettingsScope();
        TaskBusy = true;
        try
        {
            foreach (var key in selection)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await _taskService.ControlInWorkspaceAsync(key.Root, key.ProjectStateId, key.Project, key.TaskId, action,
                        cancellationToken)
                    .ConfigureAwait(true);

                if (CurrentSettingsScope() == scope)
                {
                    TaskSelection = TaskSelection.Where(item => item != key).ToArray();
                }
            }

            if (CurrentSettingsScope() == scope)
            {
                SetPreparationMessage(Localization.Tasks.ActionsApplied, DiagnosticSeverity.Info);
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or OperationCanceledException or NotSupportedException or System.Text.Json.JsonException)
        {
            if (CurrentSettingsScope() == scope)
            {
                SetPreparationMessage(exception.Message, DiagnosticSeverity.Error);
            }
        }
        finally
        {
            TaskBusy = false;
            if (aggregate)
            {
                RequestCatalogRefresh();
            }
            else
            {
                await RefreshOwningTaskContentAsync(page, authority).ConfigureAwait(true);
            }
        }
    }

    private void RefreshTaskControlAvailability()
    {
        OnPropertyChanged(nameof(CanStartSelectedTasks));
        OnPropertyChanged(nameof(CanPauseSelectedTasks));
        OnPropertyChanged(nameof(CanCancelSelectedTasks));
    }
}