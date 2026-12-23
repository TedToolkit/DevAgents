// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Tasks.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private Dictionary<TaskIssueSelection, ObservedIssue> _issueSnapshots = [];

    private Dictionary<TaskIssueSelection, RequirementInventory> _requirementInventories = [];

    [ObservableProperty]
    public partial int SelectedProjectTab { get; set; }

    internal ChatContext? ProjectChatContext
    {
        get
        {
            return _workspace.State.Manifest is { } manifest
                && SelectedProject is { IsStartupPreview: false, Registration.Identity: { } project, }
                && manifest.Projects.FirstOrDefault(item => item.Identity == project) is { } registration
                    ? new(registration.ProjectStateId, project) : null;
        }
    }

    internal AggregateChatScope? AggregateChatContext
    {
        get
        {
            if (IsAtRoot)
            {
                return new();
            }

            if (SelectedEntry is not null || RootDirectory is null)
            {
                return null;
            }

            return SelectedGroup is { } group ? new(RootDirectory, group.Provider, group.Server,
                group.IsLocal ? "local" : group.NamespacePath) : new(RootDirectory);
        }
    }

    internal ChatContext? WorkspaceChatContext
    {
        get
        {
            return _workspace.State.Manifest is { Projects.Count: > 0, } manifest
                ? new(manifest.Projects[0].ProjectStateId, manifest.Projects[0].Identity) : null;
        }
    }

    internal async Task<bool> NavigateToChatContextAsync(ChatContext context)
    {
        if (_workspace.State.Manifest is not { } manifest
            || _workspace.State.Projects.FirstOrDefault(item => item.Registration.Identity == context.Project) is not { } project
            || (manifest.WorkspaceId != context.WorkspaceId && project.Registration.ProjectStateId != context.WorkspaceId))
        {
            return false;
        }

        SelectProject(project);
        if (!HasConnectedProject && (context.IssueId is not null || context.TaskId is not null || context.PreparationId is not null))
        {
            return false;
        }

        if (context.IssueId is { } issue)
        {
            return await NavigateToManagedIssueAsync(issue).ConfigureAwait(true);
        }

        if (context.TaskId is null && context.PreparationId is null)
        {
            return true;
        }

        await LoadTaskDataAsync().ConfigureAwait(true);
        if (ProjectChatContext?.Project != context.Project)
        {
            return false;
        }

        TaskSearch = "";
        SelectedProjectTab = 1;
        SelectedTask = ProjectTasks.FirstOrDefault(item => item.Task.Id == context.TaskId);
        SelectedPreparation = PreparationRequests.FirstOrDefault(item => item.Request.Id == context.PreparationId);
        return true;
    }

    internal string ChatProjectName(RepositoryIdentity identity)
    {
        return _workspace.State.Projects.FirstOrDefault(item => item.Registration.Identity == identity)
            ?.Registration.LastKnownFullName ?? $"{identity.Provider} #{identity.RepositoryId}";
    }

    internal Task RefreshTaskDataAsync()
    {
        return LoadTaskDataAsync();
    }

    internal bool IsRestoringTaskSelection { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPrepareIssues))]
    [NotifyPropertyChangedFor(nameof(PreparationSelectionText))]
    public partial IReadOnlyList<ObservedIssue> PreparationSelection { get; set; } = [];

    [ObservableProperty]
    public partial bool QueuePreparedTasks { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<MenuChoice> PreparationChoices { get; set; } = [];

    public string PreparationSelectionText
    {
        get
        {
            return Localization.Issues.SelectionCount(PreparationSelection.Count.ToString(CultureInfo.CurrentCulture));
        }
    }

    public void SetIssueChecked(ObservedIssue issue, bool isChecked)
    {
        var remaining = PreparationSelection.Where(item => IssueIdentity(item) != IssueIdentity(issue));
        PreparationSelection = isChecked && VisibleIssues.Any(item => IssueIdentity(item) == IssueIdentity(issue))
            ? remaining.Append(issue).ToArray() : remaining.ToArray();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPrepareIssues))]
    [NotifyPropertyChangedFor(nameof(CanQueueTask))]
    [NotifyPropertyChangedFor(nameof(CanRetryPreparation))]
    [NotifyPropertyChangedFor(nameof(CanPrepareDetailIssue))]
    [NotifyPropertyChangedFor(nameof(CanAnalyzeIssue))]
    public partial bool TaskBusy { get; set; }

    [ObservableProperty]
    public partial string PreparationMessage { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LinkedTasks))]
    [NotifyPropertyChangedFor(nameof(IssueLinkedTasks))]
    [NotifyPropertyChangedFor(nameof(IssueLinkedTaskText))]
    [NotifyPropertyChangedFor(nameof(VisibleProjectTasks))]
    public partial IReadOnlyList<TaskOverview> ProjectTasks { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisiblePreparationRequests))]
    public partial IReadOnlyList<TaskPreparationItem> PreparationRequests { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleProjectTasks))]
    [NotifyPropertyChangedFor(nameof(VisiblePreparationRequests))]
    public partial string TaskSearch { get; set; } = "";

    partial void OnTaskSearchChanged(string value)
    {
        RefreshProjectTaskRows();
        RefreshAggregateTaskFilter();
    }

    private void RefreshProjectTaskRows()
    {
        if (_activeProjectPage is not { } page)
        {
            return;
        }

        var tasks = page.Tasks.Value?.Tasks ?? [];
        var requests = page.Tasks.Value?.Requests ?? [];
        var query = TaskSearch;
        WorkspaceNavigationBuilder.Reconcile(page.VisibleTasks, string.IsNullOrWhiteSpace(query) ? tasks : tasks.Where(item =>
            MatchesTask(item.Task, query) || TaskStatusText(item.Status).Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray());
        WorkspaceNavigationBuilder.Reconcile(page.VisiblePreparations, string.IsNullOrWhiteSpace(query) ? requests
            : requests.Where(item => item.SourceLabel.Contains(query, StringComparison.OrdinalIgnoreCase)
                || PreparationStatusText(item.Request.Status).Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray());
    }

    public IReadOnlyList<TaskOverview> VisibleProjectTasks
    {
        get
        {
            return _activeProjectPage?.VisibleTasks ?? [];
        }
    }

    private static bool MatchesTask(PreparedTask task, string query)
    {
        return task.Reference.Contains(query, StringComparison.OrdinalIgnoreCase)
            || task.Current.Title.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    public IReadOnlyList<TaskPreparationItem> VisiblePreparationRequests
    {
        get
        {
            return _activeProjectPage?.VisiblePreparations ?? [];
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TaskDetail))]
    [NotifyPropertyChangedFor(nameof(CanQueueTask))]
    public partial TaskOverview? SelectedTask { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreparationDetail))]
    [NotifyPropertyChangedFor(nameof(CanRetryPreparation))]
    public partial TaskPreparationItem? SelectedPreparation { get; set; }

    public bool CanPrepareIssues
    {
        get
        {
            return _taskService is not null && !_switching && !TaskBusy && PreparationSelection.Count > 0
                && (IsAggregateScope || (HasConnectedProject && SelectedProject?.IsStartupPreview == false));
        }
    }

    public bool CanQueueTask
    {
        get
        {
            return _taskService is not null && !_switching && !TaskBusy && SelectedTask?.CanQueue == true
                && SelectedProject is { IsStartupPreview: false, Issues.State: IssueSyncState.Fresh, };
        }
    }

    public bool CanRetryPreparation
    {
        get
        {
            return _taskService is not null && !_switching && !TaskBusy
                && SelectedProject is { IsStartupPreview: false, Issues.State: IssueSyncState.Fresh, } project
                && SelectedPreparation?.Request is { } request
                && request.Status is PreparationStatus.NeedsInput or PreparationStatus.Failed or PreparationStatus.Interrupted
                && request.Sources.All(previous => project.Issues.Issues.Any(source =>
                    source.Issue.State == "open" && source.Issue.Id == previous.IssueId));
        }
    }

    public bool HasTaskPreparation
    {
        get
        {
            return _taskService is not null;
        }
    }

    public IReadOnlyList<TaskOverview> LinkedTasks
    {
        get
        {
            return ProjectTasks.Where(task => task.Task.Current.Sources.Any(source => source.Source.IssueId == SelectedIssue?.Issue.Id))
                .ToArray();
        }
    }

    public string TaskDetail
    {
        get
        {
            if (SelectedTask is not { } selected)
            {
                return Localization.Tasks.SelectTask;
            }

            var task = selected.Task;
            var definition = task.Current;
            var text = new StringBuilder();
            text.AppendLine(CultureInfo.CurrentCulture, $"{task.Reference} · {definition.Title}")
                .AppendLine(CultureInfo.CurrentCulture, $"{TaskStatusText(selected.Status)} · {definition.Kind}")
                .AppendLine(CultureInfo.CurrentCulture, $"{Localization.Tasks.Target}: {definition.TargetBranch}")
                .AppendLine(CultureInfo.CurrentCulture, $"{Localization.Tasks.DefinitionRevision}: {definition.Revision}")
                .AppendLine(CultureInfo.CurrentCulture, $"{Localization.Tasks.PlanningCommit}: {definition.PlanningRevision}")
                .AppendLine(selected.Blocker).AppendLine()
                .AppendLine(Localization.Tasks.Objective).AppendLine(definition.Objective).AppendLine()
                .AppendLine(Localization.Tasks.Context)
                .AppendLine(definition.Context).AppendLine().AppendLine(Localization.Tasks.Scope);
            AppendItems(text, definition.Scope);
            text.AppendLine().AppendLine(Localization.Tasks.Constraints);
            AppendItems(text, definition.Constraints);
            text.AppendLine().AppendLine(Localization.Tasks.PendingProof).AppendLine(Localization.Tasks.OutcomeCriteria);
            AppendCriteria(text, definition.AcceptanceCriteria, TaskCriterionKind.Outcome);
            text.AppendLine().AppendLine(Localization.Tasks.FrameCriteria);
            AppendCriteria(text, definition.AcceptanceCriteria, TaskCriterionKind.Frame);

            text.AppendLine().AppendLine(Localization.Tasks.Deliverable).AppendLine(definition.Deliverable).AppendLine()
                .AppendLine(Localization.Tasks.Prerequisites);
            foreach (var prerequisite in definition.Prerequisites)
            {
                var reference = ProjectTasks.FirstOrDefault(item => item.Task.Id == prerequisite.TaskId)?.Task.Reference
                    ?? prerequisite.ExternalIssue ?? prerequisite.TaskId?.ToString(CultureInfo.InvariantCulture);
                text.AppendLine(CultureInfo.CurrentCulture, $"• {reference}: {prerequisite.RequiredOutcome}");
            }

            text.AppendLine().AppendLine(Localization.Tasks.SourceIssues);
            foreach (var source in definition.Sources)
            {
                if (!_issueSnapshots.TryGetValue(source.Source, out var snapshot)
                    || !_requirementInventories.TryGetValue(source.Source, out var inventory))
                {
                    continue;
                }

                var issue = snapshot.Issue;
                text.AppendLine(CultureInfo.CurrentCulture, $"#{issue.Number} · {issue.Title}").AppendLine(issue.Url.ToString())
                    .AppendLine(snapshot.Revision).AppendLine(issue.Body)
                    .AppendLine(CultureInfo.CurrentCulture, $"State: {issue.State} · Updated: {issue.UpdatedAt:g}")
                    .AppendLine(CultureInfo.CurrentCulture, $"Assignees: {string.Join(", ", issue.Assignees.Select(item => item.Login))}")
                    .AppendLine(CultureInfo.CurrentCulture, $"Labels: {string.Join(", ", issue.Labels.Select(item => item.Name))}")
                    .AppendLine(CultureInfo.CurrentCulture, $"Milestone: {issue.Milestone?.Title}");
                foreach (var coverage in source.Coverage)
                {
                    var criteria = definition.AcceptanceCriteria.Where(item => coverage.CriterionIds.Contains(item.Id))
                        .Select(item => item.Outcome);
                    var requirement = inventory.Requirements.FirstOrDefault(item => item.Id == coverage.RequirementId)?.Text;
                    text.AppendLine(CultureInfo.CurrentCulture, $"• {requirement} → {string.Join("; ", criteria)}");
                }

                text.AppendLine();
            }

            return text.ToString();
        }
    }

    public string PreparationDetail
    {
        get
        {
            if (SelectedPreparation is not { } selected)
            {
                return "";
            }

            var text = new StringBuilder();
            var request = selected.Request;
            text.AppendLine(CultureInfo.CurrentCulture, $"{PreparationStatusText(request.Status)} · {selected.SourceLabel}")
                .AppendLine(request.Diagnostic)
                .AppendLine(CultureInfo.CurrentCulture, $"Target: {request.EffectiveTarget} · {request.PlanningRevision}")
                .AppendLine().AppendLine(Localization.Tasks.AssessedByPlanner).AppendLine(request.Rationale)
                .AppendLine().AppendLine(Localization.Tasks.VerifiedByHarness);
            if (request.Receipts is not { Count: > 0, })
            {
                text.AppendLine(Localization.Tasks.NoReceipt);
            }

            foreach (var receipt in request.Receipts ?? [])
            {
                text.AppendLine(CultureInfo.CurrentCulture, $"{receipt.VerifiedAt:g} · {receipt.Id}");
                foreach (var check in receipt.Checks)
                {
                    text.AppendLine(CultureInfo.CurrentCulture, $"✓ {CheckText(check)}");
                }

                foreach (var revision in receipt.TaskRevisions)
                {
                    var reference = ProjectTasks.FirstOrDefault(item => item.Task.Id == revision.TaskId)?.Task.Reference
                        ?? new ProjectObjectReference(ProjectObjectKind.Task, revision.TaskId).ToString();
                    text.AppendLine(CultureInfo.CurrentCulture, $"{reference} · r{revision.DefinitionRevision}");
                }

                text.AppendLine();
            }

            foreach (var attempt in request.Attempts)
            {
                text.AppendLine(CultureInfo.CurrentCulture, $"{attempt.StartedAt:g} · {attempt.Runtime} · {attempt.ModelId}")
                    .AppendLine(CultureInfo.CurrentCulture, $"Session: {attempt.SessionId} · Run: {attempt.RunId}");
                foreach (var target in attempt.Targets ?? [])
                {
                    text.AppendLine(CultureInfo.CurrentCulture, $"• {target.Branch} · {target.Revision}");
                }
            }

            foreach (var task in ProjectTasks.Where(item => request.TaskIds.Contains(item.Task.Id)))
            {
                text.AppendLine(CultureInfo.CurrentCulture, $"{task.Task.Reference} · {task.Task.Current.Title}");
            }

            foreach (var question in request.Questions)
            {
                var reference = request.Sources.First(source => source.IssueId == question.IssueId);
                var number = _issueSnapshots.GetValueOrDefault(reference)?.Issue.Number;
                text.AppendLine(CultureInfo.CurrentCulture, $"• #{number}: {question.Question}");
            }

            return text.ToString();
        }
    }

#pragma warning disable RCS1231 // Generated command signatures require value parameters.
    [RelayCommand]
    private Task PrepareCurrentActionAsync(CancellationToken cancellationToken)
    {
        return CanPrepareIssues ? PrepareSelectedAsync(QueuePreparedTasks, PreparationSelection, cancellationToken) : Task.CompletedTask;
    }

    [RelayCommand]
    private Task PrepareCurrentDetailActionAsync(CancellationToken cancellationToken)
    {
        return CanPrepareDetailIssue && IssueDetailSource is { } source
            ? PrepareSelectedAsync(QueuePreparedTasks, [source,], cancellationToken) : Task.CompletedTask;
    }

    [RelayCommand]
    private Task PrepareOnlyAsync(CancellationToken cancellationToken)
    {
        return PrepareSelectedAsync(false, PreparationSelection, cancellationToken);
    }

    [RelayCommand]
    private Task PrepareAndQueueAsync(CancellationToken cancellationToken)
    {
        return PrepareSelectedAsync(true, PreparationSelection, cancellationToken);
    }

    [RelayCommand]
    private Task RetryPreparationAsync(CancellationToken cancellationToken)
    {
        if (!CanRetryPreparation || SelectedPreparation?.Request is not { } request || SelectedProject is not { } project)
        {
            return Task.CompletedTask;
        }

        var selected = project.Issues.Issues.Where(source => source.Issue.State == "open"
            && request.Sources.Any(previous => previous.IssueId == source.Issue.Id)).ToArray();
        return PrepareSelectedAsync(request.Queue, selected, cancellationToken);
    }
#pragma warning restore RCS1231

    [RelayCommand]
    private async Task QueueTaskAsync(CancellationToken cancellationToken)
    {
        if (!CanQueueTask || _taskService is null || SelectedTask is not { } task || SelectedProject is not { } project)
        {
            return;
        }

        var root = RootDirectory;
        var page = _activeProjectPage;
        var authority = page?.AuthorityVersion;
        TaskBusy = true;
        try
        {
            await _taskService.QueueAsync(project.Registration.Identity, task.Task.Id, cancellationToken).ConfigureAwait(true);
            if (IsCurrentProjectPage(page, authority, root, project.Registration))
            {
                SetPreparationMessage($"{task.Task.Reference} {Localization.Tasks.Queued}", DiagnosticSeverity.Info);
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or OperationCanceledException or System.Text.Json.JsonException)
        {
            if (IsCurrentProjectPage(page, authority, root, project.Registration))
            {
                SetPreparationMessage(exception.Message, DiagnosticSeverity.Error);
            }
        }
        finally
        {
            TaskBusy = false;
            await RefreshOwningTaskContentAsync(page, authority).ConfigureAwait(true);
        }
    }

    private async Task PrepareSelectedAsync(bool queue, IReadOnlyList<ObservedIssue> selected, CancellationToken cancellationToken)
    {
        if (_taskService is null || TaskBusy || selected.Count == 0)
        {
            return;
        }

        if (selected.Any(item => !item.Issue.IsOpen))
        {
            SetPreparationMessage(Localization.Tasks.PrepareOpenIssues, DiagnosticSeverity.Warning);
            return;
        }

        if (IsAggregateScope)
        {
            await PrepareAggregateIssuesAsync(queue, selected, cancellationToken).ConfigureAwait(true);
            return;
        }

        if (SelectedProject is not { } project)
        {
            return;
        }

        if (project.Issues.State != IssueSyncState.Fresh || selected.Any(item => !project.Issues.Issues.Any(source =>
                source.Issue.Id == item.Issue.Id && source.Revision == item.Revision && source.Issue.IsOpen)))
        {
            SetPreparationMessage(Localization.Tasks.PrepareRefreshIssues, DiagnosticSeverity.Warning);
            return;
        }

        var root = RootDirectory;
        var page = _activeProjectPage;
        var authority = page?.AuthorityVersion;
        TaskBusy = true;
        SetPreparationMessage(Localization.Tasks.PreparingMessage, DiagnosticSeverity.Info);
        try
        {
            var selection = selected.Select(source => new TaskIssueSelection(source.Issue.Id, source.Revision)).ToArray();
            var result = await _taskService.PrepareAsync(project.Registration.Identity, selection, queue, cancellationToken)
                .ConfigureAwait(true);
            if (!IsCurrentProjectPage(page, authority, root, project.Registration))
            {
                return;
            }

            SetPreparationMessage($"{PreparationStatusText(result.Status)} · {result.TaskIds.Count} {Localization.Tasks.CountLabel}",
                PreparationSeverity(result.Status));
            await LoadTaskDataAsync().ConfigureAwait(true);
            if (IsCurrentProjectPage(page, authority, root, project.Registration))
            {
                SelectedPreparation = PreparationRequests.FirstOrDefault(item => item.Request.Id == result.Id);
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or OperationCanceledException or System.Text.Json.JsonException)
        {
            if (IsCurrentProjectPage(page, authority, root, project.Registration))
            {
                SetPreparationMessage(exception.Message, DiagnosticSeverity.Error);
            }
        }
        finally
        {
            TaskBusy = false;
            await RefreshOwningTaskContentAsync(page, authority).ConfigureAwait(true);
        }
    }

    private async Task PrepareAggregateIssuesAsync(bool queue, IReadOnlyList<ObservedIssue> selected,
        CancellationToken cancellationToken)
    {
        var scope = CurrentSettingsScope();
        var owners = selected.GroupBy(issue => _issueOwners.GetValueOrDefault(IssueIdentity(issue))).ToArray();
        if (_taskService is null || owners.Any(batch => batch.Key?.Entry.Project is null))
        {
            SetPreparationMessage(Localization.Tasks.PrepareRefreshIssues, DiagnosticSeverity.Warning);
            return;
        }

        var batches = owners.Select(batch => (Root: batch.Key!.Root.Path, batch.Key.Path,
            batch.Key.Registration, Issues: batch.Select(issue => issue.Reference).ToArray())).ToArray();
        TaskBusy = true;
        SetPreparationMessage(Localization.Tasks.PreparingMessage, DiagnosticSeverity.Info);
        var messages = new List<string>(batches.Length);
        var severity = DiagnosticSeverity.Info;
        try
        {
            foreach (var batch in batches)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var result = await _taskService.PrepareInWorkspaceAsync(batch.Root, batch.Registration.ProjectStateId,
                        batch.Registration.Identity, batch.Issues, queue, cancellationToken)
                        .ConfigureAwait(true);
                    messages.Add($"{batch.Path}: {PreparationStatusText(result.Status)} · "
                        + $"{result.TaskIds.Count} {Localization.Tasks.CountLabel}");
                    severity = (DiagnosticSeverity)Math.Min((int)severity, (int)PreparationSeverity(result.Status));
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException
                    or ArgumentException or UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    messages.Add($"{batch.Path}: {exception.Message}");
                    severity = DiagnosticSeverity.Error;
                }

                if (CurrentSettingsScope() == scope)
                {
                    SetPreparationMessage(string.Join(Environment.NewLine, messages), severity);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Completed project preparations remain visible after cancellation.
        }
        finally
        {
            TaskBusy = false;
            foreach (var node in WorkspaceNodes.Where(node => batches.Any(batch => SameWorkspacePath(batch.Root, node.Path))))
            {
                node.NextSynchronizationAt = null;
            }

            RequestCatalogRefresh();
        }
    }

    private bool SamePresentationScope(string? root, ProjectRegistration registration)
    {
        return SameWorkspacePath(RootDirectory, root) && SelectedProject?.Registration is { } current
            && current.Identity == registration.Identity && current.ProjectStateId == registration.ProjectStateId
            && current.ConnectionId == registration.ConnectionId && current.ConnectionAccountId == registration.ConnectionAccountId;
    }

    private bool IsCurrentProjectPage(ProjectPageViewModel? page, long? authority, string? root, ProjectRegistration registration)
    {
        return page is not null && ReferenceEquals(_activeProjectPage, page) && page.AuthorityVersion == authority
            && SamePresentationScope(root, registration);
    }

    private async Task RefreshOwningTaskContentAsync(ProjectPageViewModel? page, long? authorityVersion)
    {
        if (page is null || page.AuthorityVersion != authorityVersion)
        {
            return;
        }

        if (!ReferenceEquals(_activeProjectPage, page))
        {
            page.Tasks.MarkStale();
            page.ManagedIssues.MarkStale();
            return;
        }

        await LoadTaskDataAsync().ConfigureAwait(true);
        if (!ReferenceEquals(_activeProjectPage, page) || page.AuthorityVersion != authorityVersion)
        {
            return;
        }

        await LoadManagedIssueDataAsync().ConfigureAwait(true);
    }

    private Task LoadTaskDataAsync(bool reuse = false)
    {
        if (_taskService is null || SelectedProject is not { } project || _activeProjectPage is not { } page)
        {
            ClearTaskData();
            return Task.CompletedTask;
        }

        var previous = page.Tasks.Value;
        return ReadProjectContentAsync(page, project.Registration, page.Tasks, nameof(page.Tasks), async () =>
        {
            var result = await _taskService.ReadAsync(project.Registration.Identity, CancellationToken.None).ConfigureAwait(false);
            var snapshots = result.IssueSnapshots.ToDictionary(item => item.Reference);
            var inventories = result.Inventories.ToDictionary(item => item.Source);
            var requests = result.Preparations.Select(request => new TaskPreparationItem(request,
                string.Join(", ", request.Sources.Select(source => $"#{snapshots[source].Issue.Number}")))).ToArray();
            var stableTasks = RetainEquivalentRows(previous?.Tasks, result.Tasks, item => item.Task.Id,
                ProjectContentJsonContext.Default.TaskOverview);
            var stableRequests = RetainEquivalentRows(previous?.Requests, requests, item => item.Request.Id,
                ProjectContentJsonContext.Default.TaskPreparationItem);
            return new ProjectPageViewModel.TaskData(stableTasks, stableRequests, snapshots, inventories);
        }, reuse, ApplyTaskData);
    }

    private void ApplyTaskData(ProjectPageViewModel.TaskData data)
    {
        _issueSnapshots = data.IssueSnapshots;
        _requirementInventories = data.Inventories;
        if (ReferenceEquals(ProjectTasks, data.Tasks) && ReferenceEquals(PreparationRequests, data.Requests))
        {
            return;
        }

        RestoreTaskSelection(data.Tasks, data.Requests);
        OnPropertyChanged(nameof(TaskDetail));
        OnPropertyChanged(nameof(PreparationDetail));
    }

    private void ClearTaskData()
    {
        _issueSnapshots = [];
        _requirementInventories = [];
        ProjectTasks = [];
        PreparationRequests = [];
        RefreshProjectTaskRows();
        SelectedTask = null;
        SelectedPreparation = null;
    }

    partial void OnSelectedIssueChanged(ObservedIssue? value)
    {
        OnPropertyChanged(nameof(LinkedTasks));
    }

    private void RefreshTaskLocalization()
    {
        PreparationChoices = [new(Localization.Tasks.PrepareAndQueue, true), new(Localization.Tasks.PrepareOnly, false),];
        OnPropertyChanged(nameof(PreparationSelectionText));
        RefreshProjectTaskRows();
        OnPropertyChanged(nameof(TaskDetail));
        OnPropertyChanged(nameof(PreparationDetail));
    }

    private void RestoreTaskSelection(IReadOnlyList<TaskOverview> tasks, IReadOnlyList<TaskPreparationItem> requests)
    {
        var taskId = SelectedTask?.Task.Id;
        var preparationId = SelectedPreparation?.Request.Id;
        IsRestoringTaskSelection = true;
        try
        {
            ProjectTasks = tasks;
            PreparationRequests = requests;
            RefreshProjectTaskRows();
            SelectedTask = ProjectTasks.FirstOrDefault(item => item.Task.Id == taskId);
            SelectedPreparation = PreparationRequests.FirstOrDefault(item => item.Request.Id == preparationId);
        }
        finally
        {
            IsRestoringTaskSelection = false;
        }
    }

    internal static string TaskStatusText(PreparedTaskStatus status)
    {
        return status switch
        {
            PreparedTaskStatus.Backlog => Localization.Tasks.Backlog,
            PreparedTaskStatus.Ready => Localization.Tasks.Ready,
            _ => Localization.Tasks.Blocked,
        };
    }

    internal static string PreparationStatusText(PreparationStatus status)
    {
        return status switch
        {
            PreparationStatus.Preparing => Localization.Tasks.Preparing,
            PreparationStatus.Prepared => Localization.Tasks.Prepared,
            PreparationStatus.NeedsInput => Localization.Tasks.NeedsInput,
            PreparationStatus.Interrupted => Localization.Tasks.Interrupted,
            _ => Localization.Tasks.Failed,
        };
    }

    private static void AppendCriteria(StringBuilder text, IReadOnlyList<TaskCriterion> criteria, TaskCriterionKind kind)
    {
        foreach (var criterion in criteria.Where(item => item.Kind == kind))
        {
            text.AppendLine(CultureInfo.CurrentCulture, $"• {criterion.Outcome}")
                .AppendLine(CultureInfo.CurrentCulture, $"  {Localization.Tasks.Proof}: {criterion.Proof}");
        }
    }

    private static string CheckText(PreparationCheck check)
    {
        return check switch
        {
            PreparationCheck.SourceAuthority => Localization.Tasks.CheckSourceAuthority,
            PreparationCheck.TargetContext => Localization.Tasks.CheckTargetContext,
            PreparationCheck.Coverage => Localization.Tasks.CheckCoverage,
            PreparationCheck.UniqueIdentityAndIntent => Localization.Tasks.CheckUniqueIdentityAndIntent,
            PreparationCheck.PrerequisiteGraph => Localization.Tasks.CheckPrerequisiteGraph,
            PreparationCheck.AtomicAdmission => Localization.Tasks.CheckAtomicAdmission,
            PreparationCheck.AtomicPreparation => Localization.Tasks.CheckAtomicPreparation,
            PreparationCheck.StructuredPlannerResult => Localization.Tasks.CheckStructuredPlannerResult,
            PreparationCheck.ExistingCoverage => Localization.Tasks.CheckExistingCoverage,
            _ => check.ToString(),
        };
    }

    private static void AppendItems(StringBuilder text, IReadOnlyList<string> items)
    {
        foreach (var item in items)
        {
            text.AppendLine(CultureInfo.CurrentCulture, $"• {item}");
        }
    }
}