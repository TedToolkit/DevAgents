// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.TaskControl.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private readonly HashSet<TaskSelectionKey> _validatingTasks = [];

    private readonly HashSet<TaskSelectionKey> _controllingTasks = [];

    internal TaskSelectionKey? SelectionKey(object row)
    {
        if (row is AggregateTaskItem aggregate)
        {
            return aggregate.Selection;
        }

        return row is TaskOverview overview && RootDirectory is { } root && SelectedProject?.Registration is { } owner
            ? new(root, owner.ProjectStateId, owner.Identity, overview.Task.Id) : null;
    }

    private bool IsTaskScopeOperational()
    {
        return !_switching && !IsBusy
            && (IsAggregateScope || (HasConnectedProject && SelectedProject is { IsStartupPreview: false, }));
    }

    internal bool CanControlRow(object? row, TaskControlAction action)
    {
        return row is not null && _taskService is not null && IsTaskScopeOperational()
            && SelectionKey(row) is { } key
            && !_controllingTasks.Contains(key) && !_validatingTasks.Contains(key)
            && (IsAggregateScope ? AggregateTasks.Any(item => item.Selection == key)
                : ProjectTasks.Any(item => SelectionKey(item) == key))
            && CanControlTask(key, action);
    }

    [RelayCommand(CanExecute = nameof(CanApplyPrimaryTaskAction))]
    private async Task ApplyPrimaryTaskActionAsync(object? row, CancellationToken cancellationToken)
    {
        if (TaskStatusPresentation.IsValidationPrimary(row))
        {
            await ValidateTaskRowAsync(row, cancellationToken).ConfigureAwait(true);
            return;
        }

        await ControlTaskAsync(row, TaskStatusPresentation.PrimaryAction(row), cancellationToken).ConfigureAwait(true);
    }

    private bool CanApplyPrimaryTaskAction(object? row)
    {
        return TaskStatusPresentation.IsValidationPrimary(row)
            ? CanValidateRow(row)
            : CanControlRow(row, TaskStatusPresentation.PrimaryAction(row));
    }

    internal bool CanValidateRow(object? row)
    {
        return row is not null && _taskService is not null && IsTaskScopeOperational()
            && SelectionKey(row) is { TaskId: > 0, } key
            && !_validatingTasks.Contains(key) && !_controllingTasks.Contains(key)
            && (IsAggregateScope ? AggregateTasks.FirstOrDefault(item => item.Selection == key)?.Task
                : ProjectTasks.FirstOrDefault(item => SelectionKey(item) == key)?.Task) is { } task
            && task.LastControlAction != TaskControlAction.Cancel
            && !task.IsDone;
    }

    [RelayCommand(CanExecute = nameof(CanValidateRow))]
    private async Task ValidateTaskRowAsync(object? row, CancellationToken cancellationToken)
    {
        if (row is null || !CanValidateRow(row) || _taskService is null || SelectionKey(row) is not { } key)
        {
            return;
        }

        if (DefinitionEditor is { IsDirty: true, } editor && editor.Key == key && CanEditTaskDefinition)
        {
            await FlushTaskDefinitionAutoSaveAsync(cancellationToken).ConfigureAwait(true);
            if (!string.IsNullOrEmpty(DefinitionEditMessage))
            {
                return;
            }
        }

        var page = _activeProjectPage;
        var authority = page?.AuthorityVersion;
        _validatingTasks.Add(key);
        IsValidatingTask = _validatingTasks.Count > 0;
        RefreshTaskControlAvailability();
        DefinitionEditMessage = "";
        try
        {
            var validation = await _taskService.ValidateTaskAsync(
                key.Root, key.ProjectStateId, key.Project, key.TaskId, cancellationToken)
                .ConfigureAwait(true);
            if (IsAggregateScope)
            {
                RequestCatalogRefresh();
            }
            else
            {
                await RefreshOwningTaskContentAsync(page, authority).ConfigureAwait(true);
            }

            DefinitionEditMessage = validation.Summary;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or OperationCanceledException or NotSupportedException or JsonException)
        {
            DefinitionEditMessage = exception.Message;
        }
        finally
        {
            _validatingTasks.Remove(key);
            IsValidatingTask = _validatingTasks.Count > 0;
            RefreshTaskControlAvailability();
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancelTask))]
    private async Task CancelTaskAsync(object? row, CancellationToken cancellationToken)
    {
        await ControlTaskAsync(row, TaskControlAction.Cancel, cancellationToken).ConfigureAwait(true);
    }

    private bool CanCancelTask(object? row)
    {
        return CanControlRow(row, TaskControlAction.Cancel);
    }

    private bool CanControlTask(TaskSelectionKey selection, TaskControlAction action)
    {
        if (IsAggregateScope)
        {
            var projectTasks = AggregateTasks
                .Where(item => item.Selection.ProjectStateId == selection.ProjectStateId)
                .Select(item => item.Task)
                .ToArray();
            var task = projectTasks.FirstOrDefault(item => item.Id == selection.TaskId);
            if (task?.IsArchived != false)
            {
                return false;
            }

            var status = TaskStatusPresentation.Resolve(task, projectTasks);
            var hasCancelledPrerequisite = task.Current.Prerequisites.Any(prereq => prereq.TaskId is { } depId
                && projectTasks.FirstOrDefault(item => item.Id == depId)?.LastControlAction == TaskControlAction.Cancel);
            var hasPendingPrerequisite = task.Current.Prerequisites.Any(prereq =>
                prereq.TaskId is not { } depId
                || projectTasks.FirstOrDefault(item => item.Id == depId) is not { } dep
                || !dep.IsDone);
            return action switch
            {
                TaskControlAction.Start => !hasCancelledPrerequisite && status != TaskDisplayStatus.NeedsConfirmation
                    && (task.QueueOrder is null || task.LastControlAction == TaskControlAction.Pause
                        || status == TaskDisplayStatus.Failed),
                TaskControlAction.Pause => task.QueueOrder is not null && task.LastControlAction != TaskControlAction.Pause
                    && !hasPendingPrerequisite,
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

    private async Task ControlTaskAsync(object? row, TaskControlAction action, CancellationToken cancellationToken)
    {
        if (!CanControlRow(row, action) || _taskService is null || row is null || SelectionKey(row) is not { } key)
        {
            return;
        }

        var page = _activeProjectPage;
        var aggregate = IsAggregateScope;
        var scope = CurrentSettingsScope();
        _controllingTasks.Add(key);
        RefreshTaskControlAvailability();
        try
        {
            await Task.Run(() => _taskService.ControlInWorkspaceAsync(
                key.Root, key.ProjectStateId, key.Project, key.TaskId, action, cancellationToken), cancellationToken)
                .ConfigureAwait(true);

            if (CurrentSettingsScope() == scope)
            {
                SetPreparationMessage(Localization.Tasks.ActionsApplied, DiagnosticSeverity.Info);
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or OperationCanceledException or NotSupportedException or JsonException)
        {
            if (CurrentSettingsScope() == scope)
            {
                SetPreparationMessage(exception.Message, DiagnosticSeverity.Error);
            }
        }
        finally
        {
            try
            {
                if (aggregate)
                {
                    if (action == TaskControlAction.Cancel)
                    {
                        var now = DateTimeOffset.UtcNow;
                        AggregateTasks = AggregateTasks.Select(item =>
                        {
                            if (item.Selection == key)
                            {
                                return item with
                                {
                                    Task = item.Task with
                                    {
                                        ControlHistory =
                                        [
                                            .. item.Task.ControlHistory ?? [],
                                            new(action, now, item.Task.Current.Revision),
                                        ],
                                    },
                                };
                            }

                            if (item.Selection.ProjectStateId == key.ProjectStateId
                                && !item.Task.IsArchived
                                && item.Task.QueueOrder is not null
                                && item.Task.LastControlAction != TaskControlAction.Pause
                                && item.Task.Current.Prerequisites.Any(prereq => prereq.TaskId == key.TaskId))
                            {
                                return item with
                                {
                                    Task = item.Task with
                                    {
                                        ControlHistory =
                                        [
                                            .. item.Task.ControlHistory ?? [],
                                            new(TaskControlAction.Pause, now, item.Task.Current.Revision),
                                        ],
                                    },
                                };
                            }

                            return item;
                        }).ToArray();
                        RefreshAggregateTaskFilter();
                        RefreshTaskStatusSummary();
                    }

                    RequestCatalogRefresh();
                }
                else if (ReferenceEquals(_activeProjectPage, page))
                {
                    await LoadTaskDataAsync().ConfigureAwait(true);
                }
            }
            finally
            {
                _controllingTasks.Remove(key);
                RefreshTaskControlAvailability();
            }
        }
    }

    private void RefreshTaskControlAvailability()
    {
        ApplyPrimaryTaskActionCommand.NotifyCanExecuteChanged();
        ValidateTaskRowCommand.NotifyCanExecuteChanged();
        CancelTaskCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanEditTaskDefinition));
        OnPropertyChanged(nameof(ShowNewTaskButton));
        OnPropertyChanged(nameof(CanCreateManualTask));
        OnPropertyChanged(nameof(CreateManualTaskTooltip));
        OnPropertyChanged(nameof(CanValidateTask));
        OnPropertyChanged(nameof(ValidateTaskButtonTooltip));
    }
}