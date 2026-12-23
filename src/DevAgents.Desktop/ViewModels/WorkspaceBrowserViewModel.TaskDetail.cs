// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.TaskDetail.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowProjectOverview))]
    public partial bool IsTaskDetailOpen { get; set; }

    [ObservableProperty]
    public partial int TaskDetailTab { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TaskDetailSources))]
    [NotifyPropertyChangedFor(nameof(TaskDetailDependencies), nameof(HasTaskDetailDependencies), nameof(TaskDetailAcceptance),
        nameof(IsViewingHistoricalDefinition), nameof(CanEditTaskDefinition))]
    public partial TaskDefinition? ViewedTaskDefinition { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingTaskDefinition), nameof(CanEditTaskDefinition))]
    public partial TaskDefinitionEditor? DefinitionEditor { get; set; }

    [ObservableProperty]
    public partial string DefinitionEditMessage { get; set; } = "";

    partial void OnDefinitionEditorChanged(TaskDefinitionEditor? value)
    {
        RefreshTaskControlAvailability();
    }

    public bool IsEditingTaskDefinition
    {
        get
        {
            return DefinitionEditor is not null;
        }
    }

    public bool CanEditTaskDefinition
    {
        get
        {
            return _taskService is not null && !_switching && !TaskBusy && DefinitionEditor is null
                && HasConnectedProject && SelectedProject is { IsStartupPreview: false, }
                && !IsViewingHistoricalDefinition && SelectedTask is { Task: { } task, }
                && task.LastControlAction != TaskControlAction.Cancel
                && (task.QueueOrder is null || task.LastControlAction == TaskControlAction.Pause);
        }
    }

    [RelayCommand]
    private void BeginTaskDefinitionEdit()
    {
        if (!CanEditTaskDefinition || ViewedTaskDefinition is not { } definition || SelectedTask is not { } selected
            || SelectionKey(selected) is not { } key)
        {
            return;
        }

        DefinitionEditMessage = "";
        DefinitionEditor = new(key, definition);
    }

    [RelayCommand]
    private void CancelTaskDefinitionEdit()
    {
        DefinitionEditor = null;
        DefinitionEditMessage = "";
    }

    [RelayCommand]
    private async Task SaveTaskDefinitionAsync(CancellationToken cancellationToken)
    {
        if (_taskService is null || _switching || TaskBusy || DefinitionEditor is not { } editor || SelectedTask is not { } selected
            || !HasConnectedProject || SelectedProject is not { IsStartupPreview: false, } || SelectionKey(selected) != editor.Key)
        {
            return;
        }

        if (ViewedTaskDefinition?.Revision != editor.ExpectedRevision || selected.Task.Current.Revision != editor.ExpectedRevision)
        {
            DefinitionEditMessage = Localization.Tasks.DefinitionEditStale;
            return;
        }

        var page = _activeProjectPage;
        var authority = page?.AuthorityVersion;
        TaskBusy = true;
        DefinitionEditMessage = "";
        try
        {
            await _taskService.EditDefinitionAsync(editor.Key.Root, editor.Key.ProjectStateId, editor.Key.Project, editor.Key.TaskId,
                editor.ExpectedRevision, editor.CreateEdit(), cancellationToken).ConfigureAwait(true);
            if (ReferenceEquals(DefinitionEditor, editor))
            {
                CancelTaskDefinitionEdit();
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or OperationCanceledException or NotSupportedException or System.Text.Json.JsonException)
        {
            if (ReferenceEquals(DefinitionEditor, editor))
            {
                DefinitionEditMessage = exception.Message;
            }
        }
        finally
        {
            try
            {
                await RefreshOwningTaskContentAsync(page, authority).ConfigureAwait(true);
            }
            finally
            {
                TaskBusy = false;
            }
        }
    }

    [RelayCommand]
    private void ViewTaskDefinition(TaskDefinition definition)
    {
        if (IsEditingTaskDefinition || SelectedTask?.Task.Revisions.Any(item => ReferenceEquals(item, definition)) != true)
        {
            return;
        }

        ViewedTaskDefinition = definition;
    }

    public bool HasDefinitionHistory
    {
        get
        {
            return SelectedTask?.Task.Revisions.Count > 1;
        }
    }

    public bool IsViewingHistoricalDefinition
    {
        get
        {
            return ViewedTaskDefinition is { } viewed && viewed.Revision != SelectedTask?.Task.Current.Revision;
        }
    }

    public IReadOnlyList<TaskDetailDependencyItem> TaskDetailDependencies
    {
        get
        {
            return ViewedTaskDefinition?.Prerequisites.Select(item => new TaskDetailDependencyItem(item,
                ProjectTasks.FirstOrDefault(task => task.Task.Id == item.TaskId)?.Task)).ToArray()
                ?? Array.Empty<TaskDetailDependencyItem>();
        }
    }

    public bool HasTaskDetailDependencies
    {
        get
        {
            return ViewedTaskDefinition?.Prerequisites.Count > 0;
        }
    }

    public IReadOnlyList<TaskAcceptanceItem> TaskDetailAcceptance
    {
        get
        {
            if (ViewedTaskDefinition is not { } definition)
            {
                return [];
            }

            var sources = TaskDetailSources;
            return definition.AcceptanceCriteria.Select(criterion => new TaskAcceptanceItem(criterion,
                sources.SelectMany(source => source.Coverage.Where(coverage => coverage.Criteria.Any(item => item.Id == criterion.Id))
                    .Select(coverage => new TaskAcceptanceSourceItem(source, coverage.Requirement))).ToArray())).ToArray();
        }
    }

    public bool ShowProjectOverview
    {
        get
        {
            return !IsIssueDetailOpen && !IsTaskDetailOpen;
        }
    }

    public string TaskDetailReference
    {
        get
        {
            return SelectedTask?.Task.Reference ?? "";
        }
    }

    public IReadOnlyList<TaskPreparationItem> TaskPreparationHistory
    {
        get
        {
            return SelectedTask is { } task ? PreparationRequests.Where(item => item.Request.TaskIds.Contains(task.Task.Id)).ToArray() : [];
        }
    }

    public IReadOnlyList<TaskDetailSourceItem> TaskDetailSources
    {
        get
        {
            return ViewedTaskDefinition is { } definition ? definition.Sources.Select(source => new TaskDetailSourceItem(source,
                _issueSnapshots.GetValueOrDefault(source.Source), _requirementInventories.GetValueOrDefault(source.Source), definition,
                ManagedIssues.FirstOrDefault(issue => issue.Source.Issue.Id == source.Source.IssueId)))
                .ToArray() : [];
        }
    }

    partial void OnSelectedTaskChanged(TaskOverview? oldValue, TaskOverview? newValue)
    {
        if (IsRestoringTaskSelection && newValue is null)
        {
            return;
        }

        if (newValue is null)
        {
            CancelTaskDefinitionEdit();
            IsTaskDetailOpen = false;
            ViewedTaskDefinition = null;
            return;
        }

        if (IsRestoringTaskSelection)
        {
            var revision = ViewedTaskDefinition?.Revision;
            ViewedTaskDefinition = revision == oldValue?.Task.Current.Revision ? newValue.Task.Current
                : newValue.Task.Revisions.FirstOrDefault(item => item.Revision == revision) ?? newValue.Task.Current;
            return;
        }

        if (SelectedProjectTab == 1)
        {
            ShowTaskDetail(newValue);
        }
    }

    [RelayCommand]
    internal void OpenTaskDetail(TaskOverview task)
    {
        if (IsIssueDetailOpen)
        {
            ResetIssueDetail();
        }

        SelectedProjectTab = 1;
        if (ReferenceEquals(SelectedTask, task))
        {
            ShowTaskDetail(task);
        }
        else
        {
            SelectedTask = task;
        }
    }

    private void ShowTaskDetail(TaskOverview task)
    {
        CancelTaskDefinitionEdit();
        ResetIssueDetail();
        IsTaskDetailOpen = false;
        TaskDetailTab = 0;
        ViewedTaskDefinition = task.Task.Current;
        IsTaskDetailOpen = true;
        RecordNavigation();
    }

    [RelayCommand]
    private void CloseTaskDetail()
    {
        ResetTaskDetail();
        RecordNavigation();
    }

    private void ResetTaskDetail()
    {
        CancelTaskDefinitionEdit();
        IsTaskDetailOpen = false;
        SelectedTask = null;
        ViewedTaskDefinition = null;
    }

    partial void OnTaskDetailTabChanged(int value)
    {
        if (IsTaskDetailOpen)
        {
            RecordNavigation();
        }
    }

    [RelayCommand]
    private async Task OpenTaskSourceAsync(TaskDetailSourceItem source)
    {
        var registration = SelectedProject?.Registration;
        var id = source.Source.Definition?.IssueId ?? ManagedIssues.FirstOrDefault(item =>
            item.Source.Issue.Id == source.Source.Source.IssueId)?.Id;
        if (id is { } issueId && await NavigateToManagedIssueAsync(issueId).ConfigureAwait(true))
        {
            return;
        }

        if (registration is not null && SelectedProject is { } project && project.Registration == registration
            && project.Issues.Issues.Any(item => item.Issue.Id == source.Source.Source.IssueId))
        {
            SelectedProjectTab = 0;
            ShowIssueDetail(source.Source.Source.IssueId);
        }
    }

    [RelayCommand]
    private void OpenTaskPrerequisite(TaskPrerequisite prerequisite)
    {
        if (ProjectTasks.FirstOrDefault(item => item.Task.Id == prerequisite.TaskId) is not { } task)
        {
            return;
        }

        OpenTaskDetail(task);
    }
}