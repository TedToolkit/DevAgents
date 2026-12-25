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
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private readonly Dictionary<TaskSelectionKey, TaskDefinitionEditor> _definitionDrafts = [];

    private bool _openingDirectTask;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowProjectOverview))]
    public partial bool IsTaskDetailOpen { get; set; }

    [ObservableProperty]
    public partial int TaskDetailTab { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TaskDetailSources))]
    [NotifyPropertyChangedFor(nameof(TaskDetailDependencies), nameof(HasTaskDetailDependencies), nameof(TaskDetailAcceptance),
        nameof(IsViewingHistoricalDefinition), nameof(CanEditTaskDefinition), nameof(TaskTargetBranchUrl),
        nameof(HasConfirmationItems), nameof(ConfirmationItems), nameof(CanConfirmAndSaveTaskDefinition))]
    public partial TaskDefinition? ViewedTaskDefinition { get; set; }

    public bool HasConfirmationItems
    {
        get
        {
            return ViewedTaskDefinition?.ConfirmationItems is { Count: > 0, };
        }
    }

    public IReadOnlyList<TaskConfirmationItem> ConfirmationItems
    {
        get
        {
            return ViewedTaskDefinition?.ConfirmationItems ?? [];
        }
    }

    public bool CanConfirmAndSaveTaskDefinition
    {
        get
        {
            return CanEditTaskDefinition && HasConfirmationItems;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingTaskDefinition), nameof(CanEditTaskDefinition), nameof(TaskTargetBranchUrl))]
    public partial TaskDefinitionEditor? DefinitionEditor { get; set; }

    public Uri? TaskTargetBranchUrl
    {
        get
        {
            return WorkspaceNavigationBuilder.GetBranchUrl(SelectedEntry,
                DefinitionEditor?.TargetBranch ?? ViewedTaskDefinition?.TargetBranch);
        }
    }

    [ObservableProperty]
    public partial string DefinitionEditMessage { get; set; } = "";

    partial void OnDefinitionEditorChanged(TaskDefinitionEditor? oldValue, TaskDefinitionEditor? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.Changed -= OnDefinitionContentChanged;
        }

        if (newValue is not null)
        {
            newValue.Changed += OnDefinitionContentChanged;
        }

        RefreshTaskControlAvailability();
    }

    private void OnDefinitionContentChanged(object? sender, EventArgs args)
    {
        if (sender is TaskDefinitionEditor editor)
        {
            _definitionDrafts[editor.Key] = editor;
        }

        OnPropertyChanged(nameof(IsEditingTaskDefinition));
        RefreshTaskControlAvailability();
    }

    partial void OnViewedTaskDefinitionChanged(TaskDefinition? value)
    {
        if (DefinitionEditor is not { IsDirty: true, } editor || SelectedTask is not { } selected
            || SelectionKey(selected) != editor.Key)
        {
            RebuildDefinitionEditor();
        }

        RefreshWorkflowPresentation();
    }

    private void RebuildDefinitionEditor()
    {
        if (ViewedTaskDefinition is not { } definition || SelectedTask is not { } selected || SelectionKey(selected) is not { } key)
        {
            DefinitionEditor = null;
            return;
        }

        DefinitionEditor = _definitionDrafts.GetValueOrDefault(key) ?? new(key, definition, TaskDetailAcceptance, DefaultDeliveryMode);
    }

    public bool IsEditingTaskDefinition
    {
        get
        {
            return DefinitionEditor?.IsDirty == true;
        }
    }

    public bool CanEditTaskDefinition
    {
        get
        {
            return _taskService is not null && !_switching && !TaskBusy && DefinitionEditor is not null
                && HasConnectedProject && SelectedProject is { IsStartupPreview: false, }
                && !IsViewingHistoricalDefinition && SelectedTask is { Task: { } task, }
                && task.LastControlAction != TaskControlAction.Cancel
                && (task.QueueOrder is null || task.LastControlAction == TaskControlAction.Pause
                    || task.Current.Prerequisites.Count > 0 || task.Current.ConfirmationItems is { Count: > 0, });
        }
    }

    [RelayCommand]
    private void CancelTaskDefinitionEdit()
    {
        if (DefinitionEditor is { } editor)
        {
            _definitionDrafts.Remove(editor.Key);
        }

        RebuildDefinitionEditor();
        DefinitionEditMessage = "";
    }

#pragma warning disable RCS1231 // RelayCommand requires by-value CancellationToken.
    [RelayCommand]
    private Task ConfirmAndSaveTaskDefinitionAsync(CancellationToken cancellationToken)
    {
        return SaveTaskDefinitionCoreAsync(clearConfirmationItems: true, cancellationToken);
    }

    [RelayCommand]
    private Task SaveTaskDefinitionAsync(CancellationToken cancellationToken)
    {
        return SaveTaskDefinitionCoreAsync(clearConfirmationItems: false, cancellationToken);
    }
#pragma warning restore RCS1231

#pragma warning disable RCS1231 // Async method cannot use in parameter.
    private async Task SaveTaskDefinitionCoreAsync(bool clearConfirmationItems, CancellationToken cancellationToken)
#pragma warning restore RCS1231
    {
        if (_taskService is null || _switching || TaskBusy
            || DefinitionEditor is not { } editor || (!editor.IsDirty && !clearConfirmationItems)
            || SelectedTask is not { } selected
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
                editor.ExpectedRevision, editor.CreateEdit(clearConfirmationItems), cancellationToken).ConfigureAwait(true);
            if (_definitionDrafts.TryGetValue(editor.Key, out var saved) && ReferenceEquals(saved, editor))
            {
                _definitionDrafts.Remove(editor.Key);
            }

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

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822", Justification = "Bound by Avalonia XAML.")]
    public bool HasDeliveryEvidence
    {
        get
        {
            return false;
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822", Justification = "Bound by Avalonia XAML.")]
    public IReadOnlyList<string> TaskCriterionKindOptions
    {
        get
        {
            return
            [
                Localization.Tasks.CriterionKindOutcome,
                Localization.Tasks.CriterionKindFrame,
            ];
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
            return SelectedTask?.Task.DisplayReference ?? "";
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
            DefinitionEditor = null;
            DefinitionEditMessage = "";
            IsTaskDetailOpen = false;
            ViewedTaskDefinition = null;
            return;
        }

        if (IsRestoringTaskSelection)
        {
            var revision = ViewedTaskDefinition?.Revision;
            ViewedTaskDefinition = revision == oldValue?.Task.Current.Revision ? newValue.Task.Current
                : newValue.Task.Revisions.FirstOrDefault(item => item.Revision == revision) ?? newValue.Task.Current;
            RefreshWorkflowPresentation();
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
        DefinitionEditor = null;
        DefinitionEditMessage = "";
        SelectedWorkflowStage = null;
        SelectedWorkflowGroup = null;
        WorkflowGroups = [];
        ViewedWorkflow = null;
        ResetIssueDetail();
        TaskDetailTab = 0;
        ViewedTaskDefinition = task.Task.Current;
        if (DefinitionEditor is null)
        {
            RebuildDefinitionEditor();
        }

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
        DefinitionEditor = null;
        DefinitionEditMessage = "";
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