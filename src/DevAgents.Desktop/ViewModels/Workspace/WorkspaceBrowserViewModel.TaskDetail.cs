// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.TaskDetail.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private readonly Dictionary<TaskSelectionKey, TaskDefinitionEditor> _definitionDrafts = [];

    private int _autoSaveScheduleVersion;

    private Task? _autoSaveTask;

    private int? _openTaskId;

    private bool _openingDirectTask;

    internal event Func<TaskSelectionKey, string, IReadOnlyList<TaskConfirmationItem>, Task>? TaskFieldSuggestionRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowProjectOverview))]
    public partial bool IsTaskDetailOpen { get; set; }

    [ObservableProperty]
    public partial int TaskDetailTab { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TaskDetailSources))]
    [NotifyPropertyChangedFor(nameof(TaskDetailDependencies), nameof(HasTaskDetailDependencies), nameof(TaskDetailAcceptance),
        nameof(IsViewingHistoricalDefinition), nameof(CanEditTaskDefinition), nameof(CanEditApproval), nameof(TaskTargetBranchUrl))]
    public partial TaskDefinition? ViewedTaskDefinition { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingFieldSuggestion), nameof(FieldSuggestionOptions))]
    public partial TaskFieldSuggestion? PendingFieldSuggestion { get; set; }

    public bool HasPendingFieldSuggestion
    {
        get
        {
            return PendingFieldSuggestion is not null;
        }
    }

    public IReadOnlyList<TaskFieldSuggestionOptionItem> FieldSuggestionOptions
    {
        get
        {
            if (PendingFieldSuggestion is not { Options: { Count: > 0, } options, })
            {
                return [];
            }

            return options.Select(option => new TaskFieldSuggestionOptionItem(option, FormatOptionPreview(option))).ToArray();
        }
    }

    private static string FormatOptionPreview(TaskFieldSuggestionOption option)
    {
        if (!string.IsNullOrWhiteSpace(option.SuggestedText))
        {
            return option.SuggestedText;
        }

        if (option.SuggestedList is { Count: > 0, } list)
        {
            return string.Join(Environment.NewLine, list.Select(item => $"• {item}"));
        }

        if (option.SuggestedCriteria is { Count: > 0, } criteria)
        {
            return string.Join(Environment.NewLine, criteria.Select(c => $"[{c.Kind}] {c.Outcome} (Proof: {c.Proof})"));
        }

        return "";
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanValidateTask))]
    [NotifyPropertyChangedFor(nameof(ValidateTaskButtonTooltip))]
    public partial bool IsValidatingTask { get; set; }

    [ObservableProperty]
    public partial bool IsSuggestingFieldFix { get; set; }

    private bool _creatingManualTask;

    public bool ShowNewTaskButton
    {
        get
        {
            return _taskService is not null && !IsAggregateScope && HasProject;
        }
    }

    public bool CanCreateManualTask
    {
        get
        {
            return _taskService is not null && !_creatingManualTask && HasLocalProjectContext && !IsAggregateScope;
        }
    }

    public string? CreateManualTaskTooltip
    {
        get
        {
            if (CanCreateManualTask)
            {
                return null;
            }

            if (_taskService is null)
            {
                return Localization.Tasks.PrepareUnavailable;
            }

            if (_creatingManualTask || TaskBusy)
            {
                return Localization.Tasks.PrepareBusyAction;
            }

            return Localization.Tasks.NewTaskDisabledHint;
        }
    }

    public bool CanValidateTask
    {
        get
        {
            return _taskService is not null && IsTaskScopeOperational()
                && SelectedTask is { Task: { Id: > 0, } task, }
                && SelectionKey(SelectedTask) is { } key
                && !_validatingTasks.ContainsKey(key) && !_controllingTasks.Contains(key)
                && task.LastControlAction != TaskControlAction.Cancel
                && !task.IsDone;
        }
    }

    public string? ValidateTaskButtonTooltip
    {
        get
        {
            if (CanValidateTask)
            {
                return null;
            }

            if (_taskService is null)
            {
                return Localization.Tasks.PrepareUnavailable;
            }

            if (SelectedTask is { } selected && SelectionKey(selected) is { } selectedKey
                && _validatingTasks.ContainsKey(selectedKey))
            {
                return Localization.Tasks.ValidateTaskValidating;
            }

            if (IsProjectLoading)
            {
                return Localization.Tasks.PrepareBusyLoading;
            }

            if (TaskBusy)
            {
                return Localization.Tasks.PrepareBusyAction;
            }

            if (!HasConnectedProject || SelectedProject is { IsStartupPreview: true, })
            {
                return Localization.Tasks.PrepareConnectProject;
            }

            return Localization.Tasks.ValidateTaskSelectHint;
        }
    }

    [ObservableProperty]
    public partial IReadOnlyList<string> AvailableTargetBranches { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingTaskDefinition), nameof(CanEditTaskDefinition),
        nameof(CanEditApproval), nameof(TaskTargetBranchUrl))]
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
    public partial bool IsAutoSavingTask { get; set; }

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

        NotifyRelatedWorkChanged();
        RefreshTaskControlAvailability();
        OnPropertyChanged(nameof(ActiveWorkflowProfile));
    }

    private void OnDefinitionContentChanged(object? sender, EventArgs args)
    {
        if (sender is TaskDefinitionEditor editor)
        {
            _definitionDrafts[editor.Key] = editor;
            ScheduleTaskDefinitionAutoSave(editor);
        }

        OnPropertyChanged(nameof(IsEditingTaskDefinition));
        NotifyRelatedWorkChanged();
        RefreshTaskControlAvailability();
        OnPropertyChanged(nameof(ActiveWorkflowProfile));
    }

    private void ScheduleTaskDefinitionAutoSave(TaskDefinitionEditor editor)
    {
        var version = unchecked(++_autoSaveScheduleVersion);
        _backgroundScope.Run(_ => DebounceTaskDefinitionAutoSaveAsync(editor, version));
    }

    private async Task DebounceTaskDefinitionAutoSaveAsync(TaskDefinitionEditor editor, int version)
    {
        await Task.Delay(800).ConfigureAwait(true);
        if (_autoSaveScheduleVersion != version || !ReferenceEquals(DefinitionEditor, editor) || !editor.IsDirty)
        {
            return;
        }

        await FlushTaskDefinitionAutoSaveAsync(CancellationToken.None).ConfigureAwait(true);
    }

    internal void FlushTaskDefinitionAutoSaveImmediate()
    {
        if (DefinitionEditor is not { IsDirty: true, })
        {
            return;
        }

        _backgroundScope.Run(FlushTaskDefinitionAutoSaveAsync);
    }

    internal async Task FlushTaskDefinitionAutoSaveAsync(CancellationToken cancellationToken)
    {
        unchecked
        {
            _autoSaveScheduleVersion++;
        }

        if (_autoSaveTask is { IsCompleted: false, } inFlight)
        {
            await inFlight.ConfigureAwait(true);
        }

        if (_taskService is null || TaskBusy || !IsTaskScopeOperational()
            || DefinitionEditor is not { IsDirty: true, } editor || _validatingTasks.ContainsKey(editor.Key)
            || SelectedTask is not { } selected || SelectionKey(selected) != editor.Key)
        {
            return;
        }

        var task = FlushTaskDefinitionAutoSaveCoreAsync(editor, selected, cancellationToken);
        _autoSaveTask = task;
        try
        {
            await task.ConfigureAwait(true);
        }
        finally
        {
            if (ReferenceEquals(_autoSaveTask, task))
            {
                _autoSaveTask = null;
            }
        }
    }

    private async Task FlushTaskDefinitionAutoSaveCoreAsync(
        TaskDefinitionEditor editor,
        TaskOverview selected,
        CancellationToken cancellationToken)
    {
        if (ViewedTaskDefinition?.Revision != editor.ExpectedRevision || selected.Task.Current.Revision != editor.ExpectedRevision)
        {
            DefinitionEditMessage = Localization.Tasks.DefinitionEditStale;
            return;
        }

        IsAutoSavingTask = true;
        DefinitionEditMessage = "";
        try
        {
            var passes = 0;
            while (passes++ < 4 && ReferenceEquals(DefinitionEditor, editor)
                && editor.IsDirty && !cancellationToken.IsCancellationRequested)
            {
                var savedVersion = editor.EditVersion;
                var edit = editor.CreateEdit(clearConfirmationItems: false);
                await _taskService!.EditDefinitionAsync(
                    editor.Key.Root,
                    editor.Key.ProjectStateId,
                    editor.Key.Project,
                    editor.Key.TaskId,
                    editor.ExpectedRevision,
                    edit,
                    cancellationToken).ConfigureAwait(true);

                var updatedView = await Task.Run(() => _taskService.ReadLocalInWorkspaceAsync(
                    editor.Key.Root, editor.Key.ProjectStateId, editor.Key.Project, cancellationToken), cancellationToken)
                    .ConfigureAwait(true);
                var updatedOverview = updatedView.Tasks.FirstOrDefault(item => item.Task.Id == editor.Key.TaskId);
                if (updatedOverview is not null && ReferenceEquals(DefinitionEditor, editor))
                {
                    editor.SyncFromSaved(updatedOverview.Task.Current, savedVersion);
                    if (!editor.IsDirty)
                    {
                        _definitionDrafts.Remove(editor.Key);
                    }

                    IsRestoringTaskSelection = true;
                    try
                    {
                        ProjectTasks = updatedView.Tasks;
                        if (SelectedTask?.Task.Id == editor.Key.TaskId)
                        {
                            SelectedTask = updatedOverview;
                            ViewedTaskDefinition = updatedOverview.Task.Current;
                        }

                        RefreshProjectTaskRows();
                    }
                    finally
                    {
                        IsRestoringTaskSelection = false;
                    }
                }
                else
                {
                    break;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or OperationCanceledException or NotSupportedException or JsonException)
        {
            if (ReferenceEquals(DefinitionEditor, editor))
            {
                DefinitionEditMessage = exception.Message;
            }
        }
        finally
        {
            IsAutoSavingTask = false;
            OnPropertyChanged(nameof(IsEditingTaskDefinition));
            RefreshTaskControlAvailability();
        }
    }

    partial void OnViewedTaskDefinitionChanged(TaskDefinition? value)
    {
        if (IsRestoringTaskSelection && value is not null && DefinitionEditor is { } existing && value.Revision == existing.ExpectedRevision
            && SelectedTask is { } selectedTask && SelectionKey(selectedTask) == existing.Key)
        {
            RefreshWorkflowPresentation();
            return;
        }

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

        DefinitionEditor = _definitionDrafts.GetValueOrDefault(key) ?? new(key, definition, TaskDetailAcceptance, DefaultDeliveryMode,
            selected.Task.FrozenDeliveryApproval ?? RequireDeliveryApproval);
    }

    public bool IsEditingTaskDefinition
    {
        get
        {
            return DefinitionEditor?.IsDirty == true;
        }
    }

    public bool CanEditApproval
    {
        get
        {
            return CanEditTaskDefinition && SelectedTask?.Task.FrozenDeliveryApproval is null;
        }
    }

    public bool CanEditTaskDefinition
    {
        get
        {
            return _taskService is not null && IsTaskScopeOperational() && DefinitionEditor is not null
                && !IsViewingHistoricalDefinition && !_validatingTasks.ContainsKey(DefinitionEditor.Key)
                && SelectedTask is { Task: { } task, }
                && !task.IsArchived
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

        PendingFieldSuggestion = null;
        RebuildDefinitionEditor();
        DefinitionEditMessage = "";
    }

#pragma warning disable RCS1231 // RelayCommand requires by-value CancellationToken.
    [RelayCommand]
    private async Task CreateManualTaskAsync(CancellationToken cancellationToken)
    {
        if (!CanCreateManualTask || _taskService is null || SelectedProject is not { } project || RootDirectory is not { } root)
        {
            return;
        }

        var page = _activeProjectPage;
        var authority = page?.AuthorityVersion;
        _creatingManualTask = true;
        OnPropertyChanged(nameof(CanCreateManualTask));
        OnPropertyChanged(nameof(CreateManualTaskTooltip));
        try
        {
            var created = await Task.Run(() => _taskService.CreateManualTaskAsync(
                root,
                project.Registration.ProjectStateId,
                project.Registration.Identity,
                new TaskCreateRequest(
                    Localization.Tasks.UntitledTask,
                    "Development",
                    "",
                    "",
                    [],
                    [],
                    [],
                    project.Registration.LastKnownDefaultBranch,
                    ""),
                cancellationToken), cancellationToken).ConfigureAwait(true);
            await LoadTaskDataAsync().ConfigureAwait(true);
            if (IsCurrentProjectPage(page, authority, root, project.Registration)
                && ProjectTasks.FirstOrDefault(item => item.Task.Id == created.Id) is { } createdRow)
            {
                OpenTaskDetail(createdRow);
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or OperationCanceledException or NotSupportedException or JsonException)
        {
            Status = exception.Message;
        }
        finally
        {
            _creatingManualTask = false;
            OnPropertyChanged(nameof(CanCreateManualTask));
            OnPropertyChanged(nameof(CreateManualTaskTooltip));
        }
    }

    [RelayCommand(CanExecute = nameof(CanValidateTask), AllowConcurrentExecutions = true)]
    private async Task SubmitTaskAnswersAsync()
    {
        if (DefinitionEditor is not { ConfirmationCard: { CanSubmit: true, } card, } editor)
        {
            return;
        }

        if (editor.IsDirty && _autoSaveTask is { IsCompleted: false, } saving)
        {
            await saving.ConfigureAwait(true);
        }

        if (_taskService is null || !CanEditTaskDefinition || !CanValidateTask
            || DefinitionEditor != editor || editor.ConfirmationCard != card || !card.CanSubmit
            || SelectedTask is not { } selected || SelectionKey(selected) != editor.Key
            || selected.Task.Current.Revision != editor.ExpectedRevision)
        {
            return;
        }

        var cancellationToken = _backgroundScope.Token;
        var key = editor.Key;
        var page = _activeProjectPage;
        var authority = page?.AuthorityVersion;
        var edit = editor.CreateEdit() with
        {
            ConfirmationAnswers = card.Questions.Select(question => question.BuildAnswerLine(includePrompt: false)).ToArray(),
        };
        using var observation = BeginValidation(key);
        RefreshTaskControlAvailability();
        DefinitionEditMessage = "";
        try
        {
            await _taskService.EditDefinitionAsync(key.Root, key.ProjectStateId, key.Project, key.TaskId,
                editor.ExpectedRevision, edit, cancellationToken).ConfigureAwait(true);
            _definitionDrafts.Remove(key);
            var validation = await _taskService.ValidateTaskAsync(key.Root, key.ProjectStateId, key.Project, key.TaskId,
                cancellationToken).ConfigureAwait(true);
            if (DefinitionEditor?.Key == key)
            {
                DefinitionEditMessage = validation.Summary;
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or OperationCanceledException or NotSupportedException or JsonException)
        {
            if (DefinitionEditor?.Key == key)
            {
                DefinitionEditMessage = exception.Message;
            }
        }
        finally
        {
            try
            {
                await RefreshOwningTaskContentAsync(page, authority).ConfigureAwait(true);
                if (DefinitionEditor == editor && !_definitionDrafts.ContainsKey(key)
                    && ViewedTaskDefinition?.Revision != editor.ExpectedRevision)
                {
                    RebuildDefinitionEditor();
                }
            }
            finally
            {
                EndValidation(key);
                RefreshTaskControlAvailability();
            }
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ValidateTaskAsync()
    {
        var cancellationToken = _backgroundScope.Token;
        if (!CanValidateTask || _taskService is null || SelectedProject is not { } project || RootDirectory is not { } root
            || SelectedTask is not { Task: { } task, })
        {
            return;
        }

        if (IsEditingTaskDefinition)
        {
            await SaveTaskDefinitionCoreAsync(clearConfirmationItems: false, cancellationToken).ConfigureAwait(true);
            if (!string.IsNullOrEmpty(DefinitionEditMessage))
            {
                return;
            }
        }

        var page = _activeProjectPage;
        var authority = page?.AuthorityVersion;
        var key = new TaskSelectionKey(root, project.Registration.ProjectStateId, project.Registration.Identity, task.Id);
        if (_validatingTasks.ContainsKey(key))
        {
            return;
        }

        using var observation = BeginValidation(key);
        RefreshTaskControlAvailability();
        DefinitionEditMessage = "";
        try
        {
            var validation = await _taskService.ValidateTaskAsync(
                root, project.Registration.ProjectStateId, project.Registration.Identity, task.Id, cancellationToken)
                .ConfigureAwait(true);
            await RefreshOwningTaskContentAsync(page, authority).ConfigureAwait(true);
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

    [RelayCommand]
    private async Task SuggestTaskFieldFixAsync(string affectedArea, CancellationToken cancellationToken)
    {
        if (_taskService is null || !IsTaskScopeOperational() || IsSuggestingFieldFix || string.IsNullOrWhiteSpace(affectedArea)
            || SelectedProject is not { } project || RootDirectory is not { } root
            || SelectedTask is not { Task.Id: > 0, } selected
            || SelectionKey(selected) is not { } key)
        {
            return;
        }

        if (TaskFieldSuggestionRequested is { } handler)
        {
            var issues = (selected.Task.Current.ConfirmationItems ?? [])
                .Where(item => string.Equals(item.AffectedArea, affectedArea, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            await handler(key, affectedArea, issues).ConfigureAwait(true);
            return;
        }

        IsSuggestingFieldFix = true;
        DefinitionEditMessage = "";
        try
        {
            PendingFieldSuggestion = await _taskService.SuggestTaskFieldFixAsync(
                root, project.Registration.ProjectStateId, project.Registration.Identity, selected.Task.Id, affectedArea,
                cancellationToken).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or OperationCanceledException or NotSupportedException or JsonException)
        {
            DefinitionEditMessage = exception.Message;
        }
        finally
        {
            IsSuggestingFieldFix = false;
        }
    }

    internal void ApplyFieldSuggestionOptionToTask(TaskSelectionKey key, string affectedArea, TaskFieldSuggestionOption option)
    {
        if (DefinitionEditor is not { } editor || editor.Key != key || !CanEditTaskDefinition)
        {
            return;
        }

        editor.ApplySuggestion(affectedArea, option);
        FlushTaskDefinitionAutoSaveImmediate();
    }

    [RelayCommand]
    private void ApplyFieldSuggestionOption(TaskFieldSuggestionOptionItem? optionItem)
    {
        if (PendingFieldSuggestion is not { } suggestion || optionItem is null || DefinitionEditor is null || !CanEditTaskDefinition)
        {
            return;
        }

        DefinitionEditor.ApplySuggestion(suggestion.AffectedArea, optionItem.Option);
        PendingFieldSuggestion = null;
        FlushTaskDefinitionAutoSaveImmediate();
    }

    [RelayCommand]
    private void DismissFieldSuggestion()
    {
        PendingFieldSuggestion = null;
    }

    [RelayCommand]
    private Task SaveTaskDefinitionAsync(CancellationToken cancellationToken)
    {
        return FlushTaskDefinitionAutoSaveAsync(cancellationToken);
    }
#pragma warning restore RCS1231

#pragma warning disable RCS1231 // Async method cannot use in parameter.
    private async Task SaveTaskDefinitionCoreAsync(bool clearConfirmationItems, CancellationToken cancellationToken)
#pragma warning restore RCS1231
    {
        if (_taskService is null || !IsTaskScopeOperational() || TaskBusy
            || DefinitionEditor is not { } editor || (!editor.IsDirty && !clearConfirmationItems)
            || SelectedTask is not { } selected
            || SelectionKey(selected) != editor.Key)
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
            or UnauthorizedAccessException or OperationCanceledException or NotSupportedException or JsonException)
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
            var prerequisites = !IsViewingHistoricalDefinition && DefinitionEditor is { } editor
                ? editor.Prerequisites
                : ViewedTaskDefinition?.Prerequisites;
            return prerequisites?.Select(item => new TaskDetailDependencyItem(item,
                ProjectTasks.FirstOrDefault(task => task.Task.Id == item.TaskId)?.Task)).ToArray()
                ?? Array.Empty<TaskDetailDependencyItem>();
        }
    }

    public bool HasTaskDetailDependencies
    {
        get
        {
            return TaskDetailDependencies.Count > 0;
        }
    }

    public IReadOnlyList<TaskOverview> AvailablePrerequisiteTasks
    {
        get
        {
            if (SelectedTask is not { Task.Id: var currentId, })
            {
                return [];
            }

            var existingIds = (DefinitionEditor?.Prerequisites ?? ViewedTaskDefinition?.Prerequisites ?? [])
                .Select(item => item.TaskId)
                .OfType<int>()
                .ToHashSet();
            return ProjectTasks
                .Where(item => !item.IsSample && item.Task.Id != currentId
                    && item.Status != PreparedTaskStatus.Cancelled
                    && item.Status != PreparedTaskStatus.Done
                    && !existingIds.Contains(item.Task.Id))
                .ToArray();
        }
    }

    public bool HasAvailablePrerequisiteTasks
    {
        get
        {
            return AvailablePrerequisiteTasks.Count > 0;
        }
    }

    public IReadOnlyList<ObservedIssue> AvailableLinkableIssues
    {
        get
        {
            if (SelectedProject is not { Issues.Issues: { } issues, })
            {
                return [];
            }

            var linkedIds = (DefinitionEditor?.LinkedSources ?? ViewedTaskDefinition?.Sources ?? [])
                .Select(item => item.Source.IssueId)
                .ToHashSet();
            return issues
                .Where(item => item.Issue.IsOpen && !linkedIds.Contains(item.Issue.Id))
                .ToArray();
        }
    }

    public bool HasAvailableLinkableIssues
    {
        get
        {
            return AvailableLinkableIssues.Count > 0;
        }
    }

    public bool HasDeliveryEvidence
    {
        get
        {
            return SelectedTask?.Task.Delivery is not null;
        }
    }

    public TaskDeliveryRecord? SelectedTaskDelivery
    {
        get
        {
            return SelectedTask?.Task.Delivery;
        }
    }

    public string DeliveryTotalDurationText
    {
        get
        {
            return SelectedTask?.Task.Delivery is { TotalDurationSeconds: > 0, } delivery
                ? TaskWorkflowDurationConverter.Format(TimeSpan.FromSeconds(delivery.TotalDurationSeconds))
                : "00:00:00";
        }
    }

    public string DeliveryPhaseText
    {
        get
        {
            return SelectedTask?.Task.Delivery?.DeliveryPhase switch
            {
                TaskDeliveryPhases.AWAITING_APPROVAL => Localization.ProjectSettings.AwaitingApproval,
                TaskDeliveryPhases.QUEUED_FOR_INTEGRATION => Localization.Tasks.DeliveryPhaseQueued,
                TaskDeliveryPhases.INTEGRATING => Localization.Tasks.DeliveryPhaseIntegrating,
                TaskDeliveryPhases.WAITING_FOR_CHECKS => Localization.Tasks.DeliveryPhaseWaitingChecks,
                TaskDeliveryPhases.READY_FOR_REVIEW => Localization.Tasks.DeliveryPhaseReadyForReview,
                TaskDeliveryPhases.MERGED => Localization.Tasks.DeliveryPhaseMerged,
                TaskDeliveryPhases.DELIVERED_DIRECT => Localization.Tasks.DeliveryPhaseDeliveredDirect,
                TaskDeliveryPhases.DELIVERED_LOCAL => Localization.Tasks.DeliveryPhaseDeliveredLocal,
                TaskDeliveryPhases.COMPLETED_INVESTIGATION => Localization.Tasks.DeliveryPhaseCompletedInvestigation,
                TaskDeliveryPhases.CONFLICT_REWORK => Localization.Tasks.DeliveryPhaseConflictRework,
                TaskDeliveryPhases.FUNCTIONAL_CONFLICT_ESCALATED => Localization.Tasks.DeliveryPhaseFunctionalConflict,
                TaskDeliveryPhases.CLOSED_UNMERGED => Localization.Tasks.DeliveryPhaseClosedUnmerged,
                TaskDeliveryPhases.MERGE_BLOCKED => Localization.Tasks.DeliveryPhaseMergeBlocked,
                _ => SelectedTask?.Task.Delivery?.State ?? "",
            };
        }
    }

    public bool CanRefreshDeliveryStatus
    {
        get
        {
            return SelectedTask?.Task.IsDelivering == true
                && SelectedTaskDelivery?.PullRequestNumber is > 0;
        }
    }

    [RelayCommand]
    private async Task RefreshDeliveryStatusAsync()
    {
        if (_taskService is null || SelectedTask is null || SelectedProject is not { } project)
        {
            return;
        }

        await _taskService.RefreshOpenDeliveriesAsync(project.Registration.Identity, CancellationToken.None)
            .ConfigureAwait(true);
        await LoadTaskDataAsync().ConfigureAwait(true);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmitWorkflowNeedsInput))]
    [NotifyCanExecuteChangedFor(nameof(SubmitWorkflowNeedsInputCommand))]
    public partial string WorkflowNeedsInputText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmitWorkflowNeedsInput))]
    [NotifyCanExecuteChangedFor(nameof(SubmitWorkflowNeedsInputCommand))]
    public partial bool IsSubmittingWorkflowNeedsInput { get; set; }

    public bool AwaitingDeliveryApproval
    {
        get
        {
            return SelectedTask?.Task is { IsArchived: false, Delivery.DeliveryPhase: TaskDeliveryPhases.AWAITING_APPROVAL, };
        }
    }

    public string DeliveryApprovalSummary
    {
        get
        {
            var task = SelectedTask?.Task;
            var required = task?.FrozenDeliveryApproval ?? task?.Current.RequireDeliveryApproval ?? RequireDeliveryApproval;
            var source = task?.Current.RequireDeliveryApproval is null
                ? Localization.ProjectSettings.ApprovalProject
                : Localization.ProjectSettings.ApprovalTask;
            return source + " · " + (required ? Localization.ProjectSettings.ApprovalOn : Localization.ProjectSettings.ApprovalOff);
        }
    }

    [ObservableProperty]
    public partial string DecisionError { get; set; } = "";

    [RelayCommand]
    private async Task DecideDeliveryAsync(string decision)
    {
        if (!AwaitingDeliveryApproval || IsSubmittingWorkflowNeedsInput || _taskService is null
            || SelectedTask is not { Task.Delivery.ApprovalRequestId: { } request, } selected
            || SelectionKey(selected) is not { } key || !IsTaskScopeOperational())
        {
            return;
        }

        if (FeedbackEditors.Any(item => item.IsDirty))
        {
            DecisionError = Localization.ProjectSettings.SaveFeedbackFirst;
            return;
        }

        var approve = decision == "approve";
        if (!approve && string.IsNullOrWhiteSpace(selected.Task.Delivery.PendingFeedback))
        {
            DecisionError = Localization.ProjectSettings.DeliveryFeedback;
            return;
        }

        IsSubmittingWorkflowNeedsInput = true;
        DecisionError = "";
        try
        {
            await _taskService.DecideDeliveryAsync(key.Root, key.ProjectStateId, key.Project, key.TaskId,
                request, approve ? null : "", CancellationToken.None).ConfigureAwait(true);

            if (IsAggregateScope)
            {
                RequestCatalogRefresh();
            }
            else
            {
                await LoadTaskDataAsync().ConfigureAwait(true);
            }
        }
        catch (InvalidOperationException ex)
        {
            DecisionError = ex.Message;
        }
        finally
        {
            IsSubmittingWorkflowNeedsInput = false;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmitWorkflowNeedsInput))]
    [NotifyCanExecuteChangedFor(nameof(SubmitWorkflowNeedsInputCommand))]
    public partial bool IsDictatingWorkflowInput { get; internal set; }

    [ObservableProperty]
    public partial bool IsTaskAttentionExpanded { get; set; } = true;

    public bool CanRespondToWorkflowNeedsInput
    {
        get
        {
            return _taskService is not null
                && IsTaskScopeOperational()
                && SelectedTask is { IsSample: false, } sel
                && sel.Task.Delivery?.DeliveryPhase != TaskDeliveryPhases.AWAITING_APPROVAL
                && !sel.Task.IsArchived
                && TaskStatusPresentation.Resolve(sel) == TaskDisplayStatus.NeedsInput;
        }
    }

    public string WorkflowNeedsInputReason
    {
        get
        {
            if (!CanRespondToWorkflowNeedsInput || SelectedTask?.Task is not { } task)
            {
                return "";
            }

            if (task.NeedsDeliveryInput && !string.IsNullOrWhiteSpace(task.Delivery?.StatusMessage))
            {
                return task.Delivery.StatusMessage.Trim();
            }

            var latestRev = task.WorkflowRevisions is { Count: > 0, } revs
                ? revs.LastOrDefault(r => r.DefinitionRevision == task.Current.Revision) ?? revs[^1]
                : null;
            var reason = latestRev?.Stages
                .Concat(latestRev.Slices.SelectMany(s => s.Stages))
                .Where(s => s.Attempts.Count > 0 && s.Attempts[^1].State == TaskWorkflowAttemptState.NeedsInput)
                .OrderByDescending(s => s.Attempts[^1].FinishedAt ?? s.Attempts[^1].StartedAt)
                .Select(s => s.Attempts[^1].Summary)
                .FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
            return string.IsNullOrWhiteSpace(reason) ? Localization.Tasks.NeedsInputDefaultHint : reason.Trim();
        }
    }

    public bool ShowWorkflowRetry
    {
        get
        {
            if (SelectedTask?.Task.WorkflowRevisions is not { Count: > 0, } revisions)
            {
                return false;
            }

            var workflow = revisions[^1];
            return workflow.Stages.Concat(workflow.Slices.SelectMany(item => item.Stages)).Any(stage =>
                stage.Attempts is { Count: > 0, } && stage.Attempts[^1].State == TaskWorkflowAttemptState.NeedsInput
                && stage.Attempts[^1].Evidence.Any(item => item.RequiresExplicitRetry));
        }
    }

    public bool CanSubmitWorkflowNeedsInput
    {
        get
        {
            return CanRespondToWorkflowNeedsInput
                && !IsSubmittingWorkflowNeedsInput
                && !IsDictatingWorkflowInput
                && (ShowWorkflowRetry || !string.IsNullOrWhiteSpace(WorkflowNeedsInputText));
        }
    }

    [RelayCommand(CanExecute = nameof(CanSubmitWorkflowNeedsInput))]
    private async Task SubmitWorkflowNeedsInputAsync()
    {
        if (!CanSubmitWorkflowNeedsInput || _taskService is null || SelectedTask is not { } selected
            || SelectionKey(selected) is not { } key)
        {
            return;
        }

        var guidance = ShowWorkflowRetry ? "Retry" : WorkflowNeedsInputText.Trim();
        IsSubmittingWorkflowNeedsInput = true;
        try
        {
            await Task.Run(() => _taskService.RespondToNeedsInputAsync(
                key.Root, key.ProjectStateId, key.Project, key.TaskId, guidance, CancellationToken.None))
                .ConfigureAwait(true);
            WorkflowNeedsInputText = "";
            if (IsAggregateScope)
            {
                RequestCatalogRefresh();
            }
            else
            {
                await LoadTaskDataAsync().ConfigureAwait(true);
            }

            RefreshTaskControlAvailability();
        }
        finally
        {
            IsSubmittingWorkflowNeedsInput = false;
        }
    }

    [RelayCommand]
    private void OpenDeliveryPullRequest()
    {
        if (SelectedTask?.Task.Delivery?.PullRequestUrl is not { } url)
        {
            return;
        }

        using var process = System.Diagnostics.Process.Start(
            new System.Diagnostics.ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true, });
    }

    [SuppressMessage("Performance", "CA1822", Justification = "Bound by Avalonia XAML.")]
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
            return !IsIssueDetailOpen && !IsTaskDetailOpen && !IsReviewDetailOpen;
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
            if (ViewedTaskDefinition is not { } definition)
            {
                return [];
            }

            var sources = !IsViewingHistoricalDefinition && DefinitionEditor is { } editor
                ? editor.LinkedSources
                : definition.Sources;
            return sources.Select(source =>
            {
                var snapshot = _issueSnapshots.GetValueOrDefault(source.Source)
                    ?? SelectedProject?.Issues.Issues.FirstOrDefault(item => item.Issue.Id == source.Source.IssueId);
                return new TaskDetailSourceItem(source, snapshot, _requirementInventories.GetValueOrDefault(source.Source),
                    definition, ManagedIssues.FirstOrDefault(issue => issue.Source.Issue.Id == source.Source.IssueId));
            }).ToArray();
        }
    }

    public bool HasTaskDetailSources
    {
        get
        {
            return TaskDetailSources.Count > 0;
        }
    }

    public bool HasTaskDetailRelatedWorkWarning
    {
        get
        {
            return DefinitionEditor?.HasRelatedWorkIssues == true || TaskDetailDependencies.Any(item => item.IsCancelled);
        }
    }

    private void NotifyRelatedWorkChanged()
    {
        OnPropertyChanged(nameof(TaskDetailDependencies));
        OnPropertyChanged(nameof(HasTaskDetailDependencies));
        OnPropertyChanged(nameof(HasTaskDetailRelatedWorkWarning));
        OnPropertyChanged(nameof(TaskDetailSources));
        OnPropertyChanged(nameof(HasTaskDetailSources));
        OnPropertyChanged(nameof(AvailablePrerequisiteTasks));
        OnPropertyChanged(nameof(HasAvailablePrerequisiteTasks));
        OnPropertyChanged(nameof(AvailableLinkableIssues));
        OnPropertyChanged(nameof(HasAvailableLinkableIssues));
    }

    [RelayCommand]
    private void AddTaskPrerequisite(TaskOverview? target)
    {
        if (target is null || DefinitionEditor is not { } editor || !CanEditTaskDefinition)
        {
            return;
        }

        if (!editor.AddPrerequisite(target.Task))
        {
            return;
        }

        NotifyRelatedWorkChanged();
        FlushTaskDefinitionAutoSaveImmediate();
    }

    [RelayCommand]
    private void RemoveTaskPrerequisite(TaskDetailDependencyItem? item)
    {
        if (item is null || DefinitionEditor is not { } editor || !CanEditTaskDefinition)
        {
            return;
        }

        if (!editor.RemovePrerequisite(item.Prerequisite))
        {
            return;
        }

        NotifyRelatedWorkChanged();
        FlushTaskDefinitionAutoSaveImmediate();
    }

    [RelayCommand]
    private void AddTaskRelatedIssue(ObservedIssue? issue)
    {
        if (issue is null || DefinitionEditor is not { } editor || !CanEditTaskDefinition)
        {
            return;
        }

        _issueSnapshots.TryAdd(issue.Reference, issue);
        if (!editor.AddLinkedIssue(issue))
        {
            return;
        }

        NotifyRelatedWorkChanged();
        FlushTaskDefinitionAutoSaveImmediate();
    }

    [RelayCommand]
    private void RemoveTaskRelatedIssue(TaskDetailSourceItem? source)
    {
        if (source is null || DefinitionEditor is not { } editor || !CanEditTaskDefinition)
        {
            return;
        }

        if (!editor.RemoveLinkedIssue(source.Source.Source.IssueId))
        {
            return;
        }

        NotifyRelatedWorkChanged();
        FlushTaskDefinitionAutoSaveImmediate();
    }

    partial void OnSelectedTaskChanged(TaskOverview? oldValue, TaskOverview? newValue)
    {
        OnPropertyChanged(nameof(SelectedSourceChangeText));
        if (IsRestoringTaskSelection && newValue is null)
        {
            return;
        }

        BindTrial(newValue?.Task);
        OnPropertyChanged(nameof(AwaitingDeliveryApproval));
        OnPropertyChanged(nameof(CanEditApproval));
        OnPropertyChanged(nameof(DeliveryApprovalSummary));
        if (oldValue?.Task.Id != newValue?.Task.Id || oldValue?.Task.Current.Revision != newValue?.Task.Current.Revision
            || oldValue?.Status != newValue?.Status)
        {
            IsTaskAttentionExpanded = true;
        }

        if (oldValue?.Task.Id != newValue?.Task.Id
            || oldValue?.Task.Delivery?.ApprovalRequestId != newValue?.Task.Delivery?.ApprovalRequestId)
        {
            WorkflowNeedsInputText = "";
            DecisionError = "";
        }

        if (oldValue?.Task.Id != newValue?.Task.Id)
        {
            LiveWorkflowProgressText = "";
        }

        if (newValue is null)
        {
            DefinitionEditor = null;
            DefinitionEditMessage = "";
            IsTaskDetailOpen = false;
            ViewedTaskDefinition = null;
            Delivery.Bind(null, ScopeSettings.DefaultDeliveryDetailLevel, resetDetailMode: false);
            return;
        }

        if (IsRestoringTaskSelection)
        {
            var revision = ViewedTaskDefinition?.Revision;
            ViewedTaskDefinition = revision == oldValue?.Task.Current.Revision ? newValue.Task.Current
                : newValue.Task.Revisions.FirstOrDefault(item => item.Revision == revision) ?? newValue.Task.Current;
            RefreshWorkflowPresentation();
            RefreshTaskControlAvailability();
            Delivery.Bind(newValue, ScopeSettings.DefaultDeliveryDetailLevel, resetDetailMode: false);
            return;
        }

        if (SelectedProjectTab == ProjectTabIndex.TASKS)
        {
            ShowTaskDetail(newValue);
        }

        NotifyRelatedWorkChanged();
        RefreshTaskControlAvailability();
        OnPropertyChanged(nameof(ActiveWorkflowProfile));
    }

    private long _taskNavigationVersion;

    [RelayCommand]
    internal void OpenTaskDetail(TaskOverview task)
    {
        OpenTaskDetailCore(task, bumpNavigationVersion: true);
    }

    private void OpenTaskDetailCore(TaskOverview task, bool bumpNavigationVersion)
    {
        if (bumpNavigationVersion)
        {
            _taskNavigationVersion++;
        }

        FlushTaskDefinitionAutoSaveImmediate();
        if (IsIssueDetailOpen)
        {
            ResetIssueDetail();
        }

        SelectedProjectTab = ProjectTabIndex.TASKS;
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
        _openTaskId = task.Task.Id;
        DefinitionEditor = null;
        DefinitionEditMessage = "";
        SelectedWorkflowStage = null;
        SelectedWorkflowGroup = null;
        WorkflowGroups = [];
        ViewedWorkflow = null;
        ResetIssueDetail();
        if (Equals(ViewedTaskDefinition, task.Task.Current))
        {
            RefreshWorkflowPresentation();
        }
        else
        {
            ViewedTaskDefinition = task.Task.Current;
        }

        TaskDetailTab = TaskStatusPresentation.DefaultDetailTab(task);
        LoadAvailableTargetBranches(SelectedProject, task.Task.Current.TargetBranch);
        if (DefinitionEditor is null)
        {
            RebuildDefinitionEditor();
        }

        IsTaskDetailOpen = true;
        Delivery.Bind(task, ScopeSettings.DefaultDeliveryDetailLevel, resetDetailMode: true);
        RecordNavigation();
    }

    private void LoadAvailableTargetBranches(ProjectObservation? project, string? currentBranch)
    {
        var seed = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(currentBranch))
        {
            seed.Add(currentBranch);
        }

        if (!string.IsNullOrWhiteSpace(project?.Registration.LastKnownDefaultBranch)
            && !seed.Contains(project.Registration.LastKnownDefaultBranch, StringComparer.Ordinal))
        {
            seed.Add(project.Registration.LastKnownDefaultBranch);
        }

        AvailableTargetBranches = seed;
        if (project is null)
        {
            return;
        }

        var projectIdentity = project.Registration.Identity;
        var root = RootDirectory;
        _backgroundScope.Run(_ => LoadBranchesCoreAsync(projectIdentity, root, currentBranch));
    }

    private async Task LoadBranchesCoreAsync(RepositoryIdentity identity, string? root, string? currentBranch)
    {
        try
        {
            var fetched = await _workspace.ListBranchesAsync(identity, CancellationToken.None).ConfigureAwait(true);
            if (!SameWorkspacePath(RootDirectory, root) || SelectedProject?.Registration.Identity != identity)
            {
                return;
            }

            var merged = new List<string>(fetched.Count + 1);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var branch in fetched)
            {
                if (!string.IsNullOrWhiteSpace(branch) && seen.Add(branch))
                {
                    merged.Add(branch);
                }
            }

            if (!string.IsNullOrWhiteSpace(currentBranch) && seen.Add(currentBranch))
            {
                merged.Add(currentBranch);
            }

            if (merged.Count > 0)
            {
                var preserved = DefinitionEditor?.TargetBranch;
                AvailableTargetBranches = merged;
                if (DefinitionEditor is { } editor && !string.IsNullOrWhiteSpace(preserved)
                    && editor.TargetBranch != preserved && merged.Contains(preserved, StringComparer.Ordinal))
                {
                    editor.TargetBranch = preserved;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            // Retain seeded default and current branch when Git branch enumeration is unavailable.
        }
    }

    [RelayCommand]
    private void CloseTaskDetail()
    {
        _taskNavigationVersion++;
        FlushTaskDefinitionAutoSaveImmediate();
        ResetTaskDetail();
        RecordNavigation();
    }

    private void ResetTaskDetail()
    {
        StopWorkflowDurationTimer();
        _openTaskId = null;
        DefinitionEditor = null;
        DefinitionEditMessage = "";
        IsTaskDetailOpen = false;
        SelectedTask = null;
        ViewedTaskDefinition = null;
        Delivery.Bind(null, ScopeSettings.DefaultDeliveryDetailLevel, resetDetailMode: false);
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
            SelectedProjectTab = ProjectTabIndex.ISSUES;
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