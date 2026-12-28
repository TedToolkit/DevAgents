// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Aggregates.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private readonly Dictionary<WorkspaceSettingsScope, string> _aggregateIssueQueries = [];

    private readonly Dictionary<WorkspaceSettingsScope, string> _aggregateReviewQueries = [];

    private ScopeProject[] _scopeProjects = [];

    private ScopeProject[]? _aggregateInputs;

    private bool _aggregateCatalogLoading;

    private long _aggregateGeneration;

    private Task _aggregateWork = Task.CompletedTask;

    private long _aggregateTaskFilterGeneration;

    private Task _aggregateTaskFilterWork = Task.CompletedTask;

    private long _aggregateReviewFilterGeneration;

    private Task _aggregateReviewFilterWork = Task.CompletedTask;

    private (bool Aggregate, bool Header, bool Tabs, bool Welcome, bool Browse)? _scopeAvailability;

    private Dictionary<(Uri Url, long NativeId), ScopeProject> _issueOwners = [];

    private Dictionary<(Uri Url, long NativeId), ScopeProject> _reviewOwners = [];

    private long _catalogPreviewGeneration;

    private Action? _cancelCatalogRead;

    private Task _catalogRefreshTask = Task.CompletedTask;

    private long _catalogRequestVersion;

    [ObservableProperty]
    public partial bool IsCatalogLoading { get; set; }

    [ObservableProperty]
    public partial long IssuePresentationRevision { get; set; }

    [ObservableProperty]
    public partial long ReviewPresentationRevision { get; set; }

    public bool IsAggregateScope
    {
        get
        {
            return SelectedEntry is null;
        }
    }

    public bool ShowScopeHeader
    {
        get
        {
            return HasSelection || HasSelectedGroup || HasScopeTabs;
        }
    }

    public bool HasScopeTabs
    {
        get
        {
            return HasProject || (IsAggregateScope && (IsOpen || HasRecentWorkspaces));
        }
    }

    public bool ShowWelcome
    {
        get
        {
            return !IsOpen && !HasRecentWorkspaces;
        }
    }

    public bool CanBrowseScope
    {
        get
        {
            return IsAggregateScope || HasConnectedProject;
        }
    }

    [ObservableProperty]
    public partial IReadOnlyList<AggregateTaskItem> AggregateTasks { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<AggregateReviewItem> AggregateReviews { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVisibleAggregateTasks))]
    public partial IReadOnlyList<AggregateTaskItem> VisibleAggregateTasks { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVisibleAggregateReviews))]
    public partial IReadOnlyList<AggregateReviewItem> VisibleAggregateReviews { get; set; } = [];

    partial void OnAggregateTasksChanged(IReadOnlyList<AggregateTaskItem> value)
    {
        _aggregateDownstreamCounts = CountDownstreamTasks(value.Select(item => ((TaskSelectionKey?)item.Selection, item.Task)));
        OnPropertyChanged(nameof(TaskDownstreamCounts));
        RefreshAggregateTaskFilter();
        RefreshTaskStatusSummary();
        RefreshTaskControlAvailability();
        OnPropertyChanged(nameof(TaskBranchOptions));
        OnPropertyChanged(nameof(TaskProjectOptions));
    }

    partial void OnVisibleAggregateTasksChanged(IReadOnlyList<AggregateTaskItem> value)
    {
        if (ShowTaskCanvas)
        {
            OnPropertyChanged(nameof(DependencyGraph));
        }
    }

    partial void OnAggregateReviewsChanged(IReadOnlyList<AggregateReviewItem> value)
    {
        RefreshAggregateReviewFilter();
    }

    private void RefreshAggregateTaskFilter()
    {
        if (!IsAggregateScope || _resettingTaskFilters)
        {
            return;
        }

        var generation = ++_aggregateTaskFilterGeneration;
        var tasks = AggregateTasks;
        var query = TaskSearch;
        var needsStatusFilter = TaskStatusFilter is not null
            || TaskArchiveFilter == TaskArchiveFilter.Archived
            || (TaskArchiveFilter == TaskArchiveFilter.Active && tasks.Any(item => item.Task.IsArchived));
        Dictionary<Guid, PreparedTask[]>? projectGroups = null;
        if (needsStatusFilter || !string.IsNullOrWhiteSpace(query))
        {
            projectGroups = tasks
                .GroupBy(item => item.Selection.ProjectStateId)
                .ToDictionary(group => group.Key, group => group.Select(item => item.Task).ToArray());
        }

        if (needsStatusFilter)
        {
            tasks = tasks.Where(item => MatchesTaskStatusFilter(
                TaskStatusPresentation.Resolve(item.Task, projectGroups!.GetValueOrDefault(item.Selection.ProjectStateId))))
                .ToArray();
        }

        if (TaskBranchFilter is { } branch)
        {
            tasks = tasks.Where(item => item.Task.Current.TargetBranch == branch).ToArray();
        }

        if (TaskProjectFilter is { } project)
        {
            tasks = tasks.Where(item => item.ProjectPath == project).ToArray();
        }

        _aggregateTaskFilterWork = FilterAggregateRowsAsync(_aggregateTaskFilterWork, tasks, query,
            item => MatchesTask(item.Task, query) || item.ProjectPath.Contains(query, StringComparison.OrdinalIgnoreCase)
                || TaskStatusPresentation.Text(TaskStatusPresentation.Resolve(
                    item.Task, projectGroups?.GetValueOrDefault(item.Selection.ProjectStateId)))
                    .Contains(query, StringComparison.OrdinalIgnoreCase),
            () => generation == _aggregateTaskFilterGeneration, rows => VisibleAggregateTasks = rows);
    }

    public bool HasVisibleAggregateTasks
    {
        get
        {
            return VisibleAggregateTasks.Count > 0;
        }
    }

    private void RefreshAggregateReviewFilter()
    {
        var generation = ++_aggregateReviewFilterGeneration;
        var reviews = AggregateReviews;
        var query = ReviewSearch;
        _aggregateReviewFilterWork = FilterAggregateRowsAsync(_aggregateReviewFilterWork, reviews, query,
            item => MatchesReview(item.Review, query) || item.ProjectPath.Contains(query, StringComparison.OrdinalIgnoreCase),
            () => generation == _aggregateReviewFilterGeneration, rows => VisibleAggregateReviews = rows);
    }

    private Task FilterAggregateRowsAsync<T>(Task previous, IReadOnlyList<T> source, string query, Func<T, bool> matches,
        Func<bool> isCurrent, Action<IReadOnlyList<T>> publish)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            publish(source);
        }
        else if (source.Count < 128)
        {
            publish(source.Where(matches).ToArray());
        }
        else
        {
            return ProjectPageViewModel.ProjectLatestAsync<IReadOnlyList<T>>(previous, isCurrent,
                () => source.Where(matches).ToArray(), publish, _windowCancellation);
        }

        return previous;
    }

    public bool HasVisibleAggregateReviews
    {
        get
        {
            return VisibleAggregateReviews.Count > 0;
        }
    }

    private Task RefreshCatalogProjectTasksAsync(in Guid projectStateId, RepositoryIdentity project,
        in CancellationToken cancellationToken)
    {
        var stateId = projectStateId;
        var owner = WorkspaceNodes.FirstOrDefault(node => node.Available
            && node.Preview?.Projects.Any(item =>
                item.Project.Registration.ProjectStateId == stateId
                && item.Project.Registration.Identity == project) == true);
        if (owner is null)
        {
            RequestCatalogRefresh();
            return Task.CompletedTask;
        }

        return RefreshCatalogProjectTasksAsync(owner.Path, stateId, project, cancellationToken);
    }

    private async Task RefreshCatalogProjectTasksAsync(string root, Guid projectStateId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        if (_taskService is null)
        {
            RequestCatalogRefresh();
            return;
        }

        var node = WorkspaceNodes.FirstOrDefault(item => SameWorkspacePath(item.Path, root));
        if (node?.Preview is not { } preview)
        {
            RequestCatalogRefresh();
            return;
        }

        var index = -1;
        for (var i = 0; i < preview.Projects.Count; i++)
        {
            var registration = preview.Projects[i].Project.Registration;
            if (registration.ProjectStateId == projectStateId && registration.Identity == project)
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            RequestCatalogRefresh();
            return;
        }

        try
        {
            var taskView = await Task.Run(() => _taskService.ReadLocalInWorkspaceAsync(
                root, projectStateId, project, cancellationToken), cancellationToken).ConfigureAwait(true);
            if (cancellationToken.IsCancellationRequested || node.Preview is not { } currentPreview
                || index >= currentPreview.Projects.Count)
            {
                return;
            }

            var existingProject = currentPreview.Projects[index];
            if (existingProject.Project.Registration.ProjectStateId != projectStateId
                || existingProject.Project.Registration.Identity != project)
            {
                return;
            }

            var updatedProjects = currentPreview.Projects.ToArray();
            updatedProjects[index] = existingProject with
            {
                Tasks = taskView.Tasks.Select(item => item.Task).ToArray(),
            };
            node.Preview = currentPreview with { Projects = updatedProjects, };
            RefreshAggregateScope();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Ignore cancellation when scope or window closes.
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException
            or ArgumentException)
        {
            RequestCatalogRefresh();
        }
    }

    private void RequestCatalogRefresh()
    {
        _catalogRequestVersion++;
        _catalogRefreshTask = RefreshCatalogAfterAsync(_catalogRefreshTask, _catalogRequestVersion);
    }

    private void CancelCatalogRefresh()
    {
        _catalogRequestVersion++;
        _cancelCatalogRead?.Invoke();
    }

    private void InvalidateChangedCatalogAuthority(IReadOnlyList<ConnectionObservation> previous,
        IReadOnlyList<ConnectionObservation> current)
    {
        var before = previous.ToDictionary(item => item.Connection.Id);
        var after = current.ToDictionary(item => item.Connection.Id);
        var changed = before.Keys.Where(id =>
        {
            var old = before.GetValueOrDefault(id);
            var updated = after.GetValueOrDefault(id);
            return old?.CredentialGeneration != updated?.CredentialGeneration || old?.Connected != updated?.Connected
                || old?.Connection.AccountId != updated?.Connection.AccountId;
        }).ToHashSet();
        if (changed.Count == 0)
        {
            if (after.Keys.Any(id => !before.ContainsKey(id)))
            {
                foreach (var node in WorkspaceNodes)
                {
                    node.NextSynchronizationAt = null;
                }

                RequestCatalogRefresh();
            }

            return;
        }

        CancelCatalogRefresh();
        foreach (var node in WorkspaceNodes)
        {
            node.NextSynchronizationAt = null;
            var active = SameWorkspacePath(node.Path, _workspace.State.Root);
            foreach (var entry in node.Groups.SelectMany(group => group.AllProjects).Where(entry =>
                entry.Project is { } project && changed.Contains(project.Registration.ConnectionId)))
            {
                entry.Content.InvalidateAuthority();
                if (!active && entry.Project is { } project)
                {
                    entry.UpdateObservation(entry.Checkout, new(project.Registration, null,
                        new(IssueSyncState.Disconnected, [], new([], [], []), null, null, null, null), null)
                    { IsStartupPreview = true, });
                }
            }

            if (!active && node.Preview is { } preview)
            {
                node.Preview = preview with
                {
                    Projects = preview.Projects.Where(item => !changed.Contains(item.Project.Registration.ConnectionId)).ToArray(),
                };
            }
        }

        if (IsAggregateScope)
        {
            ResetAggregateQuery();
        }

        RequestCatalogRefresh();
    }

    private async Task RefreshCatalogAfterAsync(Task previous, long version)
    {
        await previous.ConfigureAwait(true);
        if (_disposed || version != _catalogRequestVersion || _windowCancellation.IsCancellationRequested)
        {
            return;
        }

        await RefreshCatalogPreviewsAsync().ConfigureAwait(true);
    }

    private async Task RefreshCatalogPreviewsAsync()
    {
        var generation = ++_catalogPreviewGeneration;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_windowCancellation);

        // Only this operation disposes its source, after all queued workers have completed.
        var token = cancellation.Token;
        _cancelCatalogRead = cancellation.Cancel;
        IsCatalogLoading = true;
        try
        {
            var nodes = WorkspaceNodes.Where(item => item.Available).ToArray();
            using var localGate = new SemaphoreSlim(6, 6);
            await Task.WhenAll(nodes.Select(async node =>
            {
                await localGate.WaitAsync(token).ConfigureAwait(true);
                try
                {
                    if (node.Preview is null)
                    {
                        await UpdateCatalogNodeAsync(node, (path, _, _) => _workspace.ReadCatalogDirectoryAsync(path, token),
                            false, generation, token).ConfigureAwait(true);
                    }

                    if (node.Preview is not null && generation == _catalogPreviewGeneration && !token.IsCancellationRequested)
                    {
                        await UpdateCatalogNodeAsync(node,
                            (path, preview, _) => _workspace.ReadCatalogContentAsync(path, preview!, token),
                            false, generation, token).ConfigureAwait(true);
                    }
                }
                finally
                {
                    localGate.Release();
                }
            })).ConfigureAwait(true);

            var staleNodes = nodes.Where(node => !SameWorkspacePath(node.Path, RootDirectory) && (node.NextSynchronizationAt is null
                || node.NextSynchronizationAt <= DateTimeOffset.UtcNow)).ToArray();
            await ReadCatalogStageAsync(staleNodes,
                (path, preview, progress) => _workspace.SynchronizeCatalogAsync(path, token, progress, preview),
                true, generation, 4, token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Superseded catalog reads are canceled when the navigation scope changes.
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException
            or ArgumentException or JsonException or OperationCanceledException)
        {
            if (generation == _catalogPreviewGeneration && !token.IsCancellationRequested)
            {
                Status = exception.Message;
            }
        }
        finally
        {
            if (generation == _catalogPreviewGeneration)
            {
                _cancelCatalogRead = null;
                IsCatalogLoading = false;
                if (!_disposed && !token.IsCancellationRequested)
                {
                    RefreshAggregateScope();
                }
            }
        }
    }

    private async Task ReadCatalogStageAsync(IEnumerable<WorkspaceRootNode> nodes,
        Func<string, WorkspaceCatalogPreview?, IProgress<ProjectObservation>?, Task<WorkspaceCatalogPreview>> read,
        bool synchronize, long generation, int concurrency,
        CancellationToken cancellationToken)
    {
        using var gate = new SemaphoreSlim(concurrency, concurrency);
        await Task.WhenAll(nodes.Select(async node =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(true);
            try
            {
                await UpdateCatalogNodeAsync(node, read, synchronize, generation, cancellationToken).ConfigureAwait(true);
            }
            finally
            {
                gate.Release();
            }
        })).ConfigureAwait(true);
    }

    private async Task UpdateCatalogNodeAsync(WorkspaceRootNode node,
        Func<string, WorkspaceCatalogPreview?, IProgress<ProjectObservation>?, Task<WorkspaceCatalogPreview>> read,
        bool synchronize, long generation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = node.Path;
        var previous = node.Preview;
        var receiving = true;
        IProgress<ProjectObservation>? progress = synchronize ? new Progress<ProjectObservation>(observation =>
        {
            if (!receiving || generation != _catalogPreviewGeneration || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            ApplyCatalogProject(node, observation);
        }) : null;
        WorkspaceCatalogPreview preview;
        try
        {
            preview = await Task.Run(() => read(path, previous, progress), cancellationToken).ConfigureAwait(true);
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (ObjectDisposedException)
        {
            // A closed workspace no longer has a catalog to publish.
            return;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException
            or ArgumentException or JsonException)
        {
            if (generation == _catalogPreviewGeneration && !cancellationToken.IsCancellationRequested)
            {
                Status = exception.Message;
            }

            return;
        }
        finally
        {
            receiving = false;
        }

        if (generation != _catalogPreviewGeneration || !WorkspaceNodes.Contains(node))
        {
            return;
        }

        if (!SameWorkspacePath(RootDirectory, node.Path))
        {
            var groups = await Task.Run(() => WorkspaceNavigationBuilder.BuildGroups(preview.Checkouts,
                preview.Projects.Select(item => item.Project).ToArray()), cancellationToken).ConfigureAwait(true);
            if (generation != _catalogPreviewGeneration || cancellationToken.IsCancellationRequested || !WorkspaceNodes.Contains(node))
            {
                return;
            }

            if (!SameWorkspacePath(RootDirectory, node.Path))
            {
                node.Groups = WorkspaceNavigationBuilder.MergeGroups(node.Groups, groups);
            }

            node.ApplySearch(NavigationSearch);
            WithNavigationSync(UpdateVisibleWorkspaceRoots);
        }

        node.Preview = preview;
        if (synchronize || SameWorkspacePath(RootDirectory, node.Path))
        {
            var now = DateTimeOffset.UtcNow;
            var fallback = synchronize ? _workspaceOptions.IdleSyncFallbackInterval : _workspaceOptions.PreviewRefreshInterval;
            var candidate = preview.NextSynchronizationAt ?? now.Add(fallback);
            if (synchronize && candidate <= now)
            {
                candidate = now.Add(_workspaceOptions.PreviewRefreshInterval);
            }

            node.NextSynchronizationAt = candidate;
        }

        RefreshAggregateScope();
    }

    private bool _aggregateRefreshQueued;

    private void ApplyCatalogProject(WorkspaceRootNode node, ProjectObservation observation)
    {
        if (SameWorkspacePath(RootDirectory, node.Path) || !WorkspaceNodes.Contains(node))
        {
            return;
        }

        var entry = node.Groups.SelectMany(group => group.AllProjects).FirstOrDefault(item =>
            item.RelativePath == observation.Registration.CheckoutPath);
        if (entry is null || Equals(entry.Project, observation))
        {
            return;
        }

        if (entry.Project is { Reviews.FinishedAt: not null, } previous
            && previous.Registration == observation.Registration
            && observation.Issues.State != IssueSyncState.Disconnected
            && (observation.IsStartupPreview || observation.Reviews is null or { State: IssueSyncState.Pending, }))
        {
            observation = observation with { Reviews = previous.Reviews, };
        }

        entry.UpdateObservation(entry.Checkout, observation);
        if (_aggregateRefreshQueued)
        {
            return;
        }

        _aggregateRefreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _aggregateRefreshQueued = false;
            RefreshAggregateScope();
        }, DispatcherPriority.Background);
    }

    private async Task MonitorCatalogAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_workspaceOptions.SchedulerTickInterval);
        var nextContentRead = DateTimeOffset.UtcNow.Add(_workspaceOptions.CatalogDiskRefreshInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(true))
            {
                var now = DateTimeOffset.UtcNow;
                if (!IsCatalogLoading && (now >= nextContentRead || WorkspaceNodes.Any(node => node.Available
                    && (node.NextSynchronizationAt is null || node.NextSynchronizationAt <= now))))
                {
                    nextContentRead = now.Add(_workspaceOptions.CatalogDiskRefreshInterval);
                    RequestCatalogRefresh();
                    await _catalogRefreshTask.ConfigureAwait(true);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The window owns the catalog monitoring lifetime.
        }
    }

    private void RefreshAggregateScope()
    {
        RefreshScopeDiagnostics();
        var availability = (IsAggregateScope, ShowScopeHeader, HasScopeTabs, ShowWelcome, CanBrowseScope);
        var previous = _scopeAvailability;
        _scopeAvailability = availability;
        if (previous?.Aggregate != availability.IsAggregateScope)
        {
            OnPropertyChanged(nameof(IsAggregateScope));
            OnPropertyChanged(nameof(TaskDownstreamCounts));
            RefreshTaskStatusSummary();
        }

        if (previous?.Header != availability.ShowScopeHeader)
        {
            OnPropertyChanged(nameof(ShowScopeHeader));
        }

        if (previous?.Tabs != availability.HasScopeTabs)
        {
            OnPropertyChanged(nameof(HasScopeTabs));
        }

        if (previous?.Welcome != availability.ShowWelcome)
        {
            OnPropertyChanged(nameof(ShowWelcome));
        }

        if (previous?.Browse != availability.CanBrowseScope)
        {
            OnPropertyChanged(nameof(CanBrowseScope));
        }

        _backgroundScope.Run(_ => LoadScopeSettingsAsync());
        if (!IsAggregateScope || (_pendingNavigationItem is not null && !SameWorkspacePath(RootDirectory, _pendingNavigationRoot)))
        {
            _aggregateInputs = null;
            _aggregateGeneration++;
            return;
        }

        if (SelectedProjectTab > ProjectTabIndex.SETTINGS)
        {
            RunWithoutNavigationHistory(() => SelectedProjectTab = ProjectTabIndex.ISSUES);
            ReplaceCurrentNavigation();
        }

        var inputs = GetScopeProjects().ToArray();
        if (_aggregateInputs is not null && _aggregateCatalogLoading == IsCatalogLoading && _aggregateInputs.SequenceEqual(inputs))
        {
            return;
        }

        _aggregateInputs = inputs;
        _aggregateCatalogLoading = IsCatalogLoading;
        var generation = ++_aggregateGeneration;
        if (inputs.Sum(item => (long)item.Observation.Issues.Issues.Count + (item.Preview?.ManagedIssues.Count ?? 0)
                + (item.Preview?.Tasks.Count ?? 0) + (item.Preview?.Reviews.Count ?? 0)) >= 128)
        {
            _aggregateWork = ProjectPageViewModel.ProjectLatestAsync(_aggregateWork,
                () => generation == _aggregateGeneration && IsAggregateScope,
                () => BuildAggregateProjection(inputs), ApplyAggregateProjection, _windowCancellation);
        }
        else
        {
            ApplyAggregateProjection(BuildAggregateProjection(inputs));
        }
    }

    private AggregateProjection BuildAggregateProjection(ScopeProject[] inputs)
    {
        var projects = inputs.OrderByDescending(item => item.Observation is
        { IsStartupPreview: false, Issues.State: IssueSyncState.Fresh, })
            .ThenBy(item => item.Root.Path, WorkspacePathComparer).ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(item => (item.Registration.Identity, item.Registration.ProjectStateId))
            .ToArray();
        var owners = projects.SelectMany(project => project.Observation.Issues.Issues
                .Select(issue => (Key: IssueIdentity(issue), Project: project)))
            .GroupBy(item => item.Key).ToDictionary(group => group.Key, group => group.First().Project);
        var managed = projects.SelectMany(project => (project.Preview?.ManagedIssues ?? []).Where(issue =>
            owners.GetValueOrDefault(IssueIdentity(issue.Source)) == project)).ToArray();
        QueryOption[] AggregateOptions(Func<ScopeProject, IReadOnlyList<QueryOption>> select, IReadOnlyList<QueryOption> defaults)
        {
            return projects.SelectMany(select).Concat(defaults)
                .Concat(projects.Select(project => new QueryOption("project", project.Path,
                    DisplayOverride: project.Entry.DisplayName, FullName: project.Registration.LastKnownFullName)))
                .DistinctBy(option => (option.Qualifier, option.Value)).ToArray();
        }

        var options = AggregateOptions(project => IssueQuery.Options(project.Observation.Issues), IssueQuery.Options(null));
        var reviewOwners = projects.SelectMany(project => (project.Observation.Reviews?.Reviews ?? [])
                .Select(review => (Key: ReviewIdentity(review), Project: project)))
            .GroupBy(item => item.Key).ToDictionary(group => group.Key, group => group.First().Project);
        var managedReviews = projects.SelectMany(project => (project.Preview?.Reviews ?? []).Where(review =>
            reviewOwners.GetValueOrDefault((review.NativeUrl, review.NativeId)) == project)).ToArray();
        var reviewOptions = AggregateOptions(project => ReviewQuery.Options(project.Observation.Reviews), ReviewQuery.Options(null));

        // Keep task ordering stable as projects alternate between fresh and stale.
        var tasks = projects.OrderBy(project => project.Root.Path, WorkspacePathComparer)
            .ThenBy(project => project.Path, StringComparer.OrdinalIgnoreCase)
            .SelectMany(project => (project.Preview?.Tasks ?? []).Select(task =>
                new AggregateTaskItem(project.Path, project.Entry.DisplayName, project.Registration.LastKnownFullName ?? project.Path,
                    task, new(project.Root.Path, project.Registration.ProjectStateId, project.Registration.Identity, task.Id),
                    new AsyncRelayCommand(() => OpenScopeTaskAsync(project, task)),
                    IsRunning: _taskService?.IsTaskRunning(project.Registration.ProjectStateId, task.Id) == true))).ToArray();
        var reviews = projects.SelectMany(project => (project.Preview?.Reviews ?? []).Select(review =>
            new AggregateReviewItem(project.Path, review, new AsyncRelayCommand(() => OpenScopeReviewAsync(project, review.Id)))))
            .ToArray();
        return new(projects, owners, managed, options, reviewOwners, managedReviews, reviewOptions, tasks, reviews);
    }

    private void ApplyAggregateProjection(AggregateProjection projection)
    {
        var previousOwners = _issueOwners;
        var previousReviewOwners = _reviewOwners;
        var sameProjects = _scopeProjects.Length == projection.Projects.Length && _scopeProjects.Zip(projection.Projects)
            .All(pair => SameOwner(pair.First, pair.Second) && pair.First.Path == pair.Second.Path);
        _scopeProjects = projection.Projects;
        _issueOwners = projection.Owners;
        _reviewOwners = projection.ReviewOwners;
        if (PreparationSelection.Count > 0)
        {
            var retained = PreparationSelection.Where(issue => previousOwners.TryGetValue(IssueIdentity(issue), out var previous)
                && _issueOwners.TryGetValue(IssueIdentity(issue), out var current)
                && SameOwner(previous, current)).ToArray();
            if (retained.Length != PreparationSelection.Count)
            {
                PreparationSelection = retained;
            }
        }

        if (previousOwners.Count != _issueOwners.Count || _issueOwners.Any(pair =>
                !previousOwners.TryGetValue(pair.Key, out var previous) || !SameOwner(previous, pair.Value)
                || previous.Path != pair.Value.Path || !ReferenceEquals(previous.Observation.Issues.AccountAvatars,
                    pair.Value.Observation.Issues.AccountAvatars)))
        {
            IssuePresentationRevision++;
        }

        if (previousReviewOwners.Count != _reviewOwners.Count || _reviewOwners.Any(pair =>
                !previousReviewOwners.TryGetValue(pair.Key, out var previous) || !SameOwner(previous, pair.Value)
                || previous.Path != pair.Value.Path
                || !ReferenceEquals(previous.Observation.Reviews?.AccountAvatars,
                    pair.Value.Observation.Reviews?.AccountAvatars)
                || !ReferenceEquals(previous.Observation.Issues.AccountAvatars,
                    pair.Value.Observation.Issues.AccountAvatars)))
        {
            ReviewPresentationRevision++;
        }

        if (!ManagedIssues.SequenceEqual(projection.ManagedIssues))
        {
            ManagedIssues = projection.ManagedIssues;
        }

        ApplyIssueOptions(projection.Options);

        if (!Reviews.SequenceEqual(projection.ManagedReviews))
        {
            Reviews = projection.ManagedReviews;
        }

        ApplyReviewOptions(projection.ReviewOptions);

        if (!SameRows(AggregateTasks, projection.Tasks, SameTaskDisplay))
        {
            var erroredEmptyIds = projection.Projects
                .Where(item => !string.IsNullOrEmpty(item.Observation.Diagnostic))
                .Select(item => item.Registration.ProjectStateId)
                .ToHashSet();
            if (erroredEmptyIds.Count > 0 && AggregateTasks.Count > 0)
            {
                var retained = AggregateTasks
                    .Where(item => erroredEmptyIds.Contains(item.Selection.ProjectStateId)
                        && projection.Tasks.All(next => next.Selection.ProjectStateId != item.Selection.ProjectStateId))
                    .ToArray();
                AggregateTasks = retained.Length > 0
                    ? projection.Tasks.Concat(retained).ToArray()
                    : projection.Tasks;
            }
            else
            {
                AggregateTasks = projection.Tasks;
            }
        }

        if (!sameProjects || !SameRows(AggregateReviews, projection.Reviews,
                (left, right) => left.ProjectPath == right.ProjectPath && AreReviewsEquivalent(left.Review, right.Review)))
        {
            AggregateReviews = projection.Reviews;
        }

        RefreshReviewStatusSummary();

        FilterIssues();
        FilterReviews();
        NotifyActionAvailabilityChanged();
    }

    private static bool SameRows<T>(IReadOnlyList<T> previous, IReadOnlyList<T> current, Func<T, T, bool> equivalent)
    {
        return previous.Count == current.Count && previous.Zip(current, equivalent).All(same => same);
    }

    private static bool SameTaskDisplay(AggregateTaskItem first, AggregateTaskItem second)
    {
        return first.Selection == second.Selection && first.ProjectPath == second.ProjectPath
            && first.ProjectName == second.ProjectName && first.FullName == second.FullName && first.IsRunning == second.IsRunning
            && (ReferenceEquals(first.Task, second.Task) || AreTasksEquivalent(first.Task, second.Task));
    }

    private static bool SameOwner(ScopeProject first, ScopeProject second)
    {
        return first.Registration.Identity == second.Registration.Identity
            && first.Registration.ProjectStateId == second.Registration.ProjectStateId
            && SameWorkspacePath(first.Root.Path, second.Root.Path);
    }

    private void ResetAggregateQuery()
    {
        _aggregateGeneration++;
        _issueFilterGeneration++;
        _reviewFilterGeneration++;
        _aggregateInputs = null;
        _scopeProjects = Array.Empty<ScopeProject>();
        _issueOwners = [];
        _reviewOwners = [];
        _resettingIssueScope = true;
        _resettingReviewScope = true;
        try
        {
            SetIssueQuery(AggregateIssueQuery(), true);
            SetReviewQuery(AggregateReviewQuery(), true);
            _resettingTaskFilters = true;
            try
            {
                TaskSearch = "";
                TaskStatusFilter = null;
                TaskBranchFilter = null;
                TaskProjectFilter = null;
                TaskArchiveFilter = TaskArchiveFilter.Active;
            }
            finally
            {
                _resettingTaskFilters = false;
            }

            PreparationSelection = [];
            SelectedIssue = null;
            SelectedObservedReview = null;
            IssueStatus = "";
            ReviewStatus = "";
            VisibleIssues.Clear();
            VisibleObservedReviews.Clear();
            ManagedIssues = [];
            Reviews = [];
            AggregateTasks = [];
            AggregateReviews = [];
        }
        finally
        {
            _resettingIssueScope = false;
            _resettingReviewScope = false;
        }
    }

    private string AggregateIssueQuery()
    {
        return _aggregateIssueQueries.GetValueOrDefault(
            CurrentSettingsScope(),
            ScopeSettings.EffectiveOverrides.DefaultIssueQuery ?? WorkspaceScopeOverrides.DEFAULT_ISSUE_QUERY);
    }

    private string AggregateReviewQuery()
    {
        return _aggregateReviewQueries.GetValueOrDefault(
            CurrentSettingsScope(),
            ScopeSettings.EffectiveOverrides.DefaultReviewQuery ?? WorkspaceScopeOverrides.DEFAULT_REVIEW_QUERY);
    }

    private IEnumerable<ScopeProject> GetScopeProjects()
    {
        foreach (var root in IsAtRoot ? WorkspaceNodes : WorkspaceNodes.Where(node => SameWorkspacePath(node.Path, RootDirectory)))
        {
            var entries = !IsAtRoot && SelectedGroup is { } group ? group.AllProjects : root.Groups.SelectMany(item => item.AllProjects);
            var previews = root.Preview?.Projects.ToDictionary(item =>
                (item.Project.Registration.Identity, item.Project.Registration.ProjectStateId));
            foreach (var entry in entries.Where(item => item.Project is not null))
            {
                var name = entry.FullName ?? entry.RelativePath;
                if (!IsAtRoot && SelectedGroup is { IsLocal: false, } selected
                    && name.StartsWith(selected.NamespacePath + "/", StringComparison.OrdinalIgnoreCase))
                {
                    name = name[(selected.NamespacePath.Length + 1)..];
                }

                if (IsAtRoot)
                {
                    name = root.Name + "/" + name;
                }

                var observation = entry.Project!;
                var preview = previews?.GetValueOrDefault((observation.Registration.Identity, observation.Registration.ProjectStateId));
                yield return new(root, entry, observation, preview, name);
            }
        }
    }

    public string IssueProjectPath(ObservedIssue issue)
    {
        return IsAggregateScope && _issueOwners.TryGetValue(IssueIdentity(issue), out var owner) ? owner.Path : "";
    }

    public string IssueProjectName(ObservedIssue issue)
    {
        return _issueOwners.GetValueOrDefault(IssueIdentity(issue))?.Entry.DisplayName ?? "";
    }

    public string? IssueProjectTooltip(ObservedIssue issue)
    {
        var owner = _issueOwners.GetValueOrDefault(IssueIdentity(issue));
        var fullName = owner?.Registration.LastKnownFullName;
        return fullName == owner?.Entry.DisplayName ? null : fullName;
    }

    public ProjectObservation? IssueProject(ObservedIssue issue)
    {
        return IsAggregateScope ? _issueOwners.GetValueOrDefault(IssueIdentity(issue))?.Observation : SelectedProject;
    }

    public Task OpenScopeIssueAsync(ObservedIssue issue)
    {
        return WithNavigationHistoryAsync(async () =>
        {
            if (IsAggregateScope && _issueOwners.TryGetValue(IssueIdentity(issue), out var owner)
                && !await OpenScopeProjectAsync(owner).ConfigureAwait(true))
            {
                return;
            }

            SelectedIssue = SelectedProject?.Issues.Issues.FirstOrDefault(item => IssueIdentity(item) == IssueIdentity(issue));
            SelectedProjectTab = ProjectTabIndex.ISSUES;
            OpenIssueDetail();
        });
    }

    public string ReviewProjectPath(ObservedReview review)
    {
        return IsAggregateScope && _reviewOwners.TryGetValue(ReviewIdentity(review), out var owner) ? owner.Path : "";
    }

    public string ReviewProjectName(ObservedReview review)
    {
        return _reviewOwners.GetValueOrDefault(ReviewIdentity(review))?.Entry.DisplayName ?? "";
    }

    public string? ReviewProjectTooltip(ObservedReview review)
    {
        var owner = _reviewOwners.GetValueOrDefault(ReviewIdentity(review));
        var fullName = owner?.Registration.LastKnownFullName;
        return fullName == owner?.Entry.DisplayName ? null : fullName;
    }

    public ProjectObservation? ReviewProject(ObservedReview review)
    {
        return IsAggregateScope
            ? _reviewOwners.GetValueOrDefault(ReviewIdentity(review))?.Observation
            : SelectedProject ?? _reviewOwners.GetValueOrDefault(ReviewIdentity(review))?.Observation;
    }

    public Task OpenScopeReviewAsync(ObservedReview review)
    {
        return WithNavigationHistoryAsync(async () =>
        {
            var navVersion = ++_taskNavigationVersion;
            var owner = IsAggregateScope ? _reviewOwners.GetValueOrDefault(ReviewIdentity(review)) : null;
            _openingDirectReview = true;
            try
            {
                SelectedObservedReview = review;
                SelectedProjectTab = ProjectTabIndex.REVIEWS;
                ResetIssueDetail();
                ResetTaskDetail();
                ReviewsModel.OpenDetail(review);

                if (owner is not null)
                {
                    var sameOpenWorkspace = SameWorkspacePath(owner.Root.Path, _workspace.State.Root);
                    if (sameOpenWorkspace && FindNavigationProject(owner.Entry, owner.Registration) is { } currentEntry)
                    {
                        SelectEntryCore(currentEntry);
                    }
                    else
                    {
                        ShowNavigationPreview(owner.Root, owner.Entry);
                        if (!await OpenScopeProjectAsync(owner).ConfigureAwait(true) || _taskNavigationVersion != navVersion)
                        {
                            return;
                        }
                    }
                }

                if (_taskNavigationVersion != navVersion)
                {
                    return;
                }

                var current = SelectedProject?.Reviews?.Reviews.FirstOrDefault(item => ReviewIdentity(item) == ReviewIdentity(review))
                    ?? review;
                SelectedObservedReview = current;
                SelectedProjectTab = ProjectTabIndex.REVIEWS;
                ReviewsModel.OpenDetail(current);
                ReviewDetail.Bind(ReviewDetailProject, ReviewDetailSource, DetailReview, workspaceReady: true);
                RecordNavigation();
            }
            finally
            {
                _openingDirectReview = false;
            }
        });
    }

    private Task OpenScopeTaskAsync(ScopeProject project, PreparedTask previewTask)
    {
        return WithNavigationHistoryAsync(async () =>
        {
            var navVersion = ++_taskNavigationVersion;
            IReadOnlyList<PreparedTask> siblings;
            if (project.Preview?.Tasks is { Count: > 0, } previewTasks)
            {
                siblings = previewTasks.Any(item => item.Id == previewTask.Id)
                    ? previewTasks
                    : [.. previewTasks, previewTask,];
            }
            else
            {
                siblings = [previewTask,];
            }

            var seededTasks = siblings
                .Select(item => CreateImmediateTaskOverview(item, siblings, project.Registration.ProjectStateId))
                .ToArray();
            var immediate = seededTasks.FirstOrDefault(item => item.Task.Id == previewTask.Id)
                ?? CreateImmediateTaskOverview(previewTask, siblings, project.Registration.ProjectStateId);
            var sameOpenWorkspace = SameWorkspacePath(project.Root.Path, _workspace.State.Root);
            Task? localLoad = null;
            _openingDirectTask = true;
            try
            {
                _openTaskId = previewTask.Id;
                SelectedProjectTab = ProjectTabIndex.TASKS;
                IsTaskDetailOpen = true;
                if (sameOpenWorkspace && FindNavigationProject(project.Entry, project.Registration) is { } currentEntry)
                {
                    SelectEntryCore(currentEntry);
                }
                else
                {
                    ShowNavigationPreview(project.Root, project.Entry);
                }

                if (ProjectTasks.All(item => item.Task.Id != previewTask.Id))
                {
                    IsRestoringTaskSelection = true;
                    try
                    {
                        ProjectTasks = seededTasks;
                        RefreshProjectTaskRows();
                    }
                    finally
                    {
                        IsRestoringTaskSelection = false;
                    }
                }

                OpenTaskDetailCore(immediate, bumpNavigationVersion: false);
                RefreshTaskControlAvailability();
                localLoad = LoadTaskDataAsync(reuse: false);

                if (!sameOpenWorkspace)
                {
                    var opened = await OpenScopeProjectAsync(project).ConfigureAwait(true);
                    if (!opened || _taskNavigationVersion != navVersion)
                    {
                        return;
                    }
                }

                if (_taskNavigationVersion != navVersion)
                {
                    return;
                }

                SelectedProjectTab = ProjectTabIndex.TASKS;
                if (IsTaskDetailOpen && SelectedTask?.Task.Id == previewTask.Id)
                {
                    LoadAvailableTargetBranches(SelectedProject, ViewedTaskDefinition?.TargetBranch);
                    RefreshTaskControlAvailability();
                }
                else
                {
                    var existing = ProjectTasks.FirstOrDefault(item => item.Task.Id == previewTask.Id);
                    OpenTaskDetailCore(existing ?? immediate, bumpNavigationVersion: false);
                }
            }
            finally
            {
                _openingDirectTask = false;
            }

            if (localLoad is not null)
            {
                await localLoad.ConfigureAwait(true);
            }
            else
            {
                await LoadTaskDataAsync(reuse: true).ConfigureAwait(true);
            }
        });
    }

    private TaskOverview CreateImmediateTaskOverview(PreparedTask task, IReadOnlyList<PreparedTask> siblings, in Guid projectStateId)
    {
        var isSample = task.Id <= 0;
        if (task.LastControlAction == TaskControlAction.Cancel)
        {
            return new(task, PreparedTaskStatus.Cancelled, null, IsSample: isSample);
        }

        if (task.IsDone)
        {
            return new(task, PreparedTaskStatus.Done, null, IsSample: isSample);
        }

        var hasCancelledPrerequisite = task.Current.Prerequisites.Any(prereq => prereq.TaskId is { } depId
            && siblings.FirstOrDefault(item => item.Id == depId)?.LastControlAction == TaskControlAction.Cancel);
        if (hasCancelledPrerequisite)
        {
            return new(task, PreparedTaskStatus.Blocked, null, CanQueue: false, CanPause: false, CanCancel: true, IsSample: isSample);
        }

        if (task.Current.ConfirmationItems is { Count: > 0, } confirmationItems)
        {
            var summary = confirmationItems.Count == 1
                ? confirmationItems[0].Question
                : $"{confirmationItems[0].Question} (+{confirmationItems.Count - 1})";
            return new(task, PreparedTaskStatus.NeedsConfirmation, summary,
                CanQueue: false, CanPause: false, CanCancel: true, IsSample: isSample);
        }

        var isRunning = _taskService?.IsTaskRunning(projectStateId, task.Id) == true;
        if (task.QueueOrder is null)
        {
            return new(task, PreparedTaskStatus.Backlog, null, CanQueue: true, CanCancel: true, IsSample: isSample, IsRunning: isRunning);
        }

        if (task.LastControlAction == TaskControlAction.Pause)
        {
            return new(task, PreparedTaskStatus.Paused, null, CanQueue: true, CanCancel: true, IsSample: isSample, IsRunning: isRunning);
        }

        var hasPendingPrerequisite = task.Current.Prerequisites.Any(prereq =>
            prereq.TaskId is not { } depId
            || siblings.FirstOrDefault(item => item.Id == depId) is not { } dep
            || !dep.IsDone);
        if (hasPendingPrerequisite)
        {
            return new(task, PreparedTaskStatus.Blocked, "Prerequisite outcomes are outstanding.",
                CanQueue: false, CanPause: false, CanCancel: true, IsSample: isSample, IsRunning: isRunning);
        }

        if (task.IsDelivering)
        {
            return new(task, PreparedTaskStatus.Delivering, task.Delivery?.StatusMessage,
                CanQueue: false, CanPause: true, CanCancel: true, IsSample: isSample, IsRunning: isRunning);
        }

        var canRetryFailed = TaskStatusPresentation.Resolve(task, siblings) == TaskDisplayStatus.Failed;
        return new(task, PreparedTaskStatus.Ready, null,
            CanQueue: canRetryFailed, CanPause: true, CanCancel: true, IsSample: isSample, IsRunning: isRunning);
    }

    private Task OpenScopeReviewAsync(ScopeProject project, int id)
    {
        return WithNavigationHistoryAsync(async () =>
        {
            _openingDirectReview = true;
            try
            {
                var immediate = project.Observation.Reviews?.Reviews.FirstOrDefault(item => item.PullRequest.Id == id);
                if (immediate is not null)
                {
                    SelectedObservedReview = immediate;
                    SelectedProjectTab = ProjectTabIndex.REVIEWS;
                    ResetIssueDetail();
                    ResetTaskDetail();
                    ReviewsModel.OpenDetail(immediate);
                }

                if (!await OpenScopeProjectAsync(project).ConfigureAwait(true))
                {
                    return;
                }

                await NavigateToReviewAsync(id).ConfigureAwait(true);
                ReviewDetail.Bind(ReviewDetailProject, ReviewDetailSource, DetailReview, workspaceReady: true);
            }
            finally
            {
                _openingDirectReview = false;
            }
        });
    }

    private Task<bool> OpenScopeProjectAsync(ScopeProject project)
    {
        return ActivateNavigationAsync(project.Entry, project.Root, project.Registration);
    }

    private sealed record AggregateProjection(ScopeProject[] Projects, Dictionary<(Uri Url, long NativeId), ScopeProject> Owners,
        IReadOnlyList<ManagedIssue> ManagedIssues, IReadOnlyList<QueryOption> Options,
        Dictionary<(Uri Url, long NativeId), ScopeProject> ReviewOwners, IReadOnlyList<ManagedReview> ManagedReviews,
        IReadOnlyList<QueryOption> ReviewOptions, IReadOnlyList<AggregateTaskItem> Tasks,
        IReadOnlyList<AggregateReviewItem> Reviews);

    private sealed record ScopeProject(WorkspaceRootNode Root, WorkspaceProjectEntry Entry, ProjectObservation Observation,
        WorkspaceProjectPreview? Preview, string Path)
    {
        public ProjectRegistration Registration
        {
            get
            {
                return Observation.Registration;
            }
        }
    }
}