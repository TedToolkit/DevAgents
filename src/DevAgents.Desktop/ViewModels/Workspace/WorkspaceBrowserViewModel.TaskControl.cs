// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.TaskControl.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using Avalonia.Threading;

using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private readonly Dictionary<TaskSelectionKey, ActiveAgentWorkItem> _validatingTasks = [];

    private readonly HashSet<TaskSelectionKey> _controllingTasks = [];

    private readonly Dictionary<TaskSelectionKey, CancellationTokenSource> _pendingStarts = [];

    public IReadOnlyCollection<ActiveAgentWorkItem> ValidationWork
    {
        get
        {
            return _validatingTasks.Values;
        }
    }

    public string TaskConfirmationLabel
    {
        get
        {
            return DefinitionEditor is { } editor && _validatingTasks.TryGetValue(editor.Key, out var item)
                ? item.StatusLabel : Localization.Tasks.NeedsConfirmation;
        }
    }

    private AgentQueueObservation BeginValidation(TaskSelectionKey key)
    {
        var item = new ActiveAgentWorkItem(FindTask(key)?.Current.Title ?? Localization.Tasks.ValidateTask,
            AgentActivityPresentation.ShortProjectName(ChatProjectName(key.Project)),
            Localization.StatusBar.WorkValidating, MaterialIconKind.ClipboardCheckOutline,
            IsRunning: true, CanCancel: false, PreparationRequestId: null, NavigationChatContext: null, OpenChat: false);
        _validatingTasks.Add(key, item);
        IsValidatingTask = true;
        OnPropertyChanged(nameof(ValidationWork));
        return new(waiting => Dispatcher.UIThread.Post(() =>
        {
            if (!_validatingTasks.TryGetValue(key, out var current) || !ReferenceEquals(current, item))
            {
                return;
            }

            item = item with
            {
                IsRunning = !waiting,
                StatusLabel = waiting ? Localization.StatusBar.WorkQueued : Localization.StatusBar.WorkValidating,
            };
            _validatingTasks[key] = item;
            OnPropertyChanged(nameof(ValidationWork));
            OnPropertyChanged(nameof(TaskConfirmationLabel));
        }));
    }

    private void EndValidation(TaskSelectionKey key)
    {
        _validatingTasks.Remove(key);
        IsValidatingTask = _validatingTasks.Count > 0;
        OnPropertyChanged(nameof(ValidationWork));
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

    private bool IsTaskScopeOperational()
    {
        return IsAggregateScope || HasLocalProjectContext;
    }

    internal bool CanControlRow(object? row, TaskControlAction action)
    {
        return row is not null && _taskService is not null && IsTaskScopeOperational()
            && SelectionKey(row) is { } key
            && !_validatingTasks.ContainsKey(key)
            && (!_controllingTasks.Contains(key) || (action == TaskControlAction.Cancel && _pendingStarts.ContainsKey(key)))
            && (IsAggregateScope
                ? AggregateTasks.Any(item => item.Selection == key)
                : ProjectTasks.Any(item => SelectionKey(item) == key)
                    || (SelectedTask is { } selected && SelectionKey(selected) == key))
            && CanControlTask(key, action);
    }

    [RelayCommand(CanExecute = nameof(CanApplyPrimaryTaskAction), AllowConcurrentExecutions = true)]
    private Task ApplyPrimaryTaskActionAsync(object? row)
    {
        // Token-taking AsyncRelayCommands cancel the previous row even with concurrent executions enabled.
        return TaskStatusPresentation.IsValidationPrimary(row)
            ? ValidateTaskRowAsync(row)
            : ControlTaskAsync(row, TaskStatusPresentation.PrimaryAction(row), _backgroundScope.Token);
    }

    private bool CanApplyPrimaryTaskAction(object? row)
    {
        return TaskStatusPresentation.IsValidationPrimary(row)
            ? CanValidateRow(row)
            : CanControlRow(row, TaskStatusPresentation.PrimaryAction(row));
    }

    private PreparedTask[] ProjectTasksForSelection(TaskSelectionKey key)
    {
        if (IsAggregateScope)
        {
            return AggregateTasks.Where(item => item.Selection.ProjectStateId == key.ProjectStateId)
                .Select(item => item.Task)
                .ToArray();
        }

        if (ProjectTasks.Count > 0)
        {
            return ProjectTasks.Select(item => item.Task).ToArray();
        }

        return SelectedTask is { } selected && SelectionKey(selected)?.ProjectStateId == key.ProjectStateId
            ? [selected.Task,]
            : [];
    }

    private PreparedTask? FindTask(TaskSelectionKey key)
    {
        return IsAggregateScope
            ? AggregateTasks.FirstOrDefault(item => item.Selection == key)?.Task
            : ProjectTasks.FirstOrDefault(item => SelectionKey(item) == key)?.Task
                ?? (SelectedTask is { } selected && SelectionKey(selected) == key ? selected.Task : null);
    }

    internal bool CanOpenTaskActionsMenu(object? row)
    {
        return CanCancelTask(row) || CanValidateRow(row);
    }

    internal bool CanValidateRow(object? row)
    {
        return row is not null && _taskService is not null && IsTaskScopeOperational()
            && SelectionKey(row) is { TaskId: > 0, } key
            && !_validatingTasks.ContainsKey(key) && !_controllingTasks.Contains(key)
            && FindTask(key) is { } task
            && task.LastControlAction != TaskControlAction.Cancel
            && !task.IsDone;
    }

    [RelayCommand(CanExecute = nameof(CanValidateRow), AllowConcurrentExecutions = true)]
    private async Task ValidateTaskRowAsync(object? row)
    {
        var cancellationToken = _backgroundScope.Token;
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
        if (_validatingTasks.ContainsKey(key))
        {
            return;
        }

        using var observation = BeginValidation(key);
        RefreshTaskControlAvailability();
        DefinitionEditMessage = "";
        try
        {
            var validation = await Task.Run(() => _taskService.ValidateTaskAsync(
                key.Root, key.ProjectStateId, key.Project, key.TaskId, cancellationToken), cancellationToken)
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
            EndValidation(key);
            RefreshTaskControlAvailability();
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancelTask), AllowConcurrentExecutions = true)]
    private Task CancelTaskAsync(object? row)
    {
        return ControlTaskAsync(row, TaskControlAction.Cancel, _backgroundScope.Token);
    }

    private bool CanCancelTask(object? row)
    {
        return CanControlRow(row, TaskControlAction.Cancel);
    }

    private bool CanControlTask(TaskSelectionKey selection, TaskControlAction action)
    {
        if (action == TaskControlAction.Start && FindTask(selection) is { } current
            && SourceChangeText(current, selection.ProjectStateId).Length > 0)
        {
            return false;
        }

        if (IsAggregateScope)
        {
            var projectTasks = ProjectTasksForSelection(selection);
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
                    && (task.QueueOrder is null || task.HasUnstartedQueueEntry || task.LastControlAction == TaskControlAction.Pause
                        || status == TaskDisplayStatus.Failed),
                TaskControlAction.Pause => task.QueueOrder is not null && task.LastControlAction != TaskControlAction.Pause
                    && !hasPendingPrerequisite,
                TaskControlAction.Cancel => true,
                _ => false,
            };
        }

        var projectTask = ProjectTasks.FirstOrDefault(item => SelectionKey(item) == selection)
            ?? (SelectedTask is { } selected && SelectionKey(selected) == selection ? selected : null);
        if (projectTask is null)
        {
            return false;
        }

        return action switch
        {
            TaskControlAction.Start => projectTask.CanQueue,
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
        using var start = action == TaskControlAction.Start
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken) : null;
        _controllingTasks.Add(key);
        TaskActionError = "";
        if (IsTaskDetailOpen && SelectedTask is { } selected && SelectionKey(selected) == key)
        {
            DefinitionEditMessage = "";
        }

        if (start is not null)
        {
            _pendingStarts.Add(key, start);
            cancellationToken = start.Token;
            MarkTaskQueuedLocally(key);
            if (IsTaskDetailOpen && SelectedTask is { } sel && SelectionKey(sel) == key)
            {
                TaskDetailTab = TaskDetailTabIndex.WORKFLOW;
            }
        }

        // Cancel takes ownership before interrupting Start. The old completion must not unlock or overwrite Cancel.
        var interrupted = action == TaskControlAction.Cancel ? _pendingStarts.GetValueOrDefault(key) : null;
        if (interrupted is not null)
        {
            _pendingStarts.Remove(key);
        }

        RefreshTaskControlAvailability();
        var succeeded = false;
        try
        {
            if (interrupted is not null)
            {
                await interrupted.CancelAsync().ConfigureAwait(true);
            }

            await Task.Run(() => _taskService.ControlInWorkspaceAsync(
                key.Root, key.ProjectStateId, key.Project, key.TaskId, action, cancellationToken), cancellationToken)
                .ConfigureAwait(true);
            succeeded = true;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or OperationCanceledException or NotSupportedException or JsonException)
        {
            if (start?.IsCancellationRequested != true && CurrentSettingsScope() == scope)
            {
                if (IsTaskDetailOpen && SelectedTask is { } current && SelectionKey(current) == key)
                {
                    DefinitionEditMessage = exception.Message;
                }
                else
                {
                    TaskActionError = exception.Message;
                }
            }
        }
        finally
        {
            if (start is null || (_pendingStarts.TryGetValue(key, out var owner) && owner == start))
            {
                // Once Start is committed, a slow refresh must not keep the queued row locked.
                if (start is not null)
                {
                    _pendingStarts.Remove(key);
                    _controllingTasks.Remove(key);
                    RefreshTaskControlAvailability();
                }

                try
                {
                    if (aggregate)
                    {
                        if (succeeded && action == TaskControlAction.Cancel)
                        {
                            ApplyAggregateCancellation(key);
                        }

                        _backgroundScope.Run(ct => RefreshCatalogProjectTasksAsync(key.Root, key.ProjectStateId, key.Project, ct));
                    }
                    else if (ReferenceEquals(_activeProjectPage, page)
                        || (SelectedProject?.Registration is { } current && SameWorkspacePath(RootDirectory, key.Root)
                            && current.ProjectStateId == key.ProjectStateId && current.Identity == key.Project))
                    {
                        await LoadTaskDataAsync().ConfigureAwait(true);
                    }
                }
                finally
                {
                    if (start is null)
                    {
                        _controllingTasks.Remove(key);
                        RefreshTaskControlAvailability();
                    }
                }
            }
        }
    }

    private void ApplyAggregateCancellation(TaskSelectionKey key)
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
                            new(TaskControlAction.Cancel, now, item.Task.Current.Revision),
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

    private void MarkTaskQueuedLocally(TaskSelectionKey key)
    {
        var now = DateTimeOffset.UtcNow;
        if (IsAggregateScope)
        {
            AggregateTasks = AggregateTasks.Select(item =>
            {
                if (item.Selection != key)
                {
                    return item;
                }

                var updatedTask = item.Task with
                {
                    QueueOrder = item.Task.QueueOrder ?? 1,
                    ControlHistory =
                    [
                        .. item.Task.ControlHistory ?? [],
                        new(TaskControlAction.Start, now, item.Task.Current.Revision),
                    ],
                };
                return item with { Task = updatedTask, IsRunning = false, };
            }).ToArray();
            RefreshAggregateTaskFilter();
            RefreshTaskStatusSummary();
            return;
        }

        var changed = false;
        var updatedRows = ProjectTasks.Select(item =>
        {
            if (SelectionKey(item) != key)
            {
                return item;
            }

            changed = true;
            var updatedTask = item.Task with
            {
                QueueOrder = item.Task.QueueOrder ?? 1,
                ControlHistory =
                [
                    .. item.Task.ControlHistory ?? [],
                    new(TaskControlAction.Start, now, item.Task.Current.Revision),
                ],
            };
            return item with
            {
                Task = updatedTask,
                Status = PreparedTaskStatus.Ready,
                Blocker = null,
                CanQueue = false,
                CanPause = true,
                CanCancel = true,
                IsRunning = false,
            };
        }).ToArray();
        if (!changed)
        {
            return;
        }

        IsRestoringTaskSelection = true;
        try
        {
            ProjectTasks = updatedRows;
            if (SelectedTask is { } selected && SelectionKey(selected) == key)
            {
                SelectedTask = updatedRows.FirstOrDefault(item => SelectionKey(item) == key);
            }

            RefreshProjectTaskRows();
        }
        finally
        {
            IsRestoringTaskSelection = false;
        }

        RefreshTaskStatusSummary();
        RefreshTaskControlAvailability();
    }

    public string TaskDefinitionEditDisabledReason
    {
        get
        {
            if (!IsTaskScopeOperational())
            {
                return Localization.Disabled.WorkspaceBusy;
            }

            if (SelectedTask is { } selected && SelectionKey(selected) is { } key)
            {
                if (_validatingTasks.ContainsKey(key))
                {
                    return Localization.Disabled.TaskValidating;
                }

                if (_controllingTasks.Contains(key))
                {
                    return Localization.Disabled.TaskActionInProgress;
                }
            }

            return Localization.Disabled.TaskDefinitionReadOnly;
        }
    }

    internal string PrimaryTaskActionDisabledReason(object? row)
    {
        if (row is null || _taskService is null)
        {
            return Localization.Disabled.TaskActionUnavailable;
        }

        if (!IsTaskScopeOperational())
        {
            return Localization.Disabled.WorkspaceBusy;
        }

        if (SelectionKey(row) is not { } key)
        {
            return Localization.Disabled.TaskActionUnavailable;
        }

        if (_validatingTasks.ContainsKey(key))
        {
            return Localization.Disabled.TaskValidating;
        }

        if (_controllingTasks.Contains(key))
        {
            return Localization.Disabled.TaskActionInProgress;
        }

        var task = FindTask(key);
        if (task is null)
        {
            return Localization.Disabled.TaskActionUnavailable;
        }

        if (task.IsArchived)
        {
            return Localization.Disabled.TaskArchived;
        }

        if (TaskStatusPresentation.IsValidationPrimary(row))
        {
            return Localization.Disabled.TaskActionUnavailable;
        }

        return TaskStatusPresentation.PrimaryAction(row) switch
        {
            TaskControlAction.Start => ResolveStartDisabledReason(key, task),
            TaskControlAction.Pause => ResolvePauseDisabledReason(key, task),
            _ => Localization.Disabled.TaskActionUnavailable,
        };
    }

    private string ResolveStartDisabledReason(TaskSelectionKey key, PreparedTask task)
    {
        if (SourceChangeText(task, key.ProjectStateId) is { Length: > 0, } changed)
        {
            return changed;
        }

        var projectTasks = ProjectTasksForSelection(key);
        var hasCancelledPrerequisite = task.Current.Prerequisites.Any(prereq => prereq.TaskId is { } depId
            && projectTasks.FirstOrDefault(item => item.Id == depId)?.LastControlAction == TaskControlAction.Cancel);
        if (hasCancelledPrerequisite)
        {
            return Localization.Disabled.TaskPrerequisiteCancelled;
        }

        var status = TaskStatusPresentation.Resolve(task, projectTasks);
        if (status == TaskDisplayStatus.NeedsConfirmation)
        {
            return Localization.Disabled.TaskNeedsValidation;
        }

        if (!IsAggregateScope
            && ProjectTasks.FirstOrDefault(item => SelectionKey(item) == key) is { IsSample: false, } row
            && !string.IsNullOrWhiteSpace(row.Blocker))
        {
            return row.Blocker;
        }

        return Localization.Disabled.TaskActionUnavailable;
    }

    private string ResolvePauseDisabledReason(TaskSelectionKey key, PreparedTask task)
    {
        var projectTasks = ProjectTasksForSelection(key);
        var hasPendingPrerequisite = task.Current.Prerequisites.Any(prereq =>
            prereq.TaskId is not { } depId
            || projectTasks.FirstOrDefault(item => item.Id == depId) is not { } dep
            || !dep.IsDone);
        return hasPendingPrerequisite
            ? Localization.Disabled.TaskBlockedByPrerequisites
            : Localization.Disabled.TaskActionUnavailable;
    }

    private void RefreshTaskControlAvailability()
    {
        ApplyPrimaryTaskActionCommand.NotifyCanExecuteChanged();
        ValidateTaskRowCommand.NotifyCanExecuteChanged();
        SubmitTaskAnswersCommand.NotifyCanExecuteChanged();
        CancelTaskCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanEditTaskDefinition));
        OnPropertyChanged(nameof(TaskDefinitionEditDisabledReason));
        OnPropertyChanged(nameof(ShowNewTaskButton));
        OnPropertyChanged(nameof(CanCreateManualTask));
        OnPropertyChanged(nameof(CreateManualTaskTooltip));
        OnPropertyChanged(nameof(CanValidateTask));
        OnPropertyChanged(nameof(TaskConfirmationLabel));
        OnPropertyChanged(nameof(ValidateTaskButtonTooltip));
    }
}