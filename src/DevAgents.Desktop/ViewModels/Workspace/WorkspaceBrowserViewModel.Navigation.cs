// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Navigation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private long _homeNavigationVersion;

    private static StringComparer WorkspacePathComparer { get; } = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private IReadOnlyList<WorkspaceRootNode> _workspaceNodes = [];

    private object? _pendingNavigationItem;

    private string? _pendingNavigationRoot;

    private TreeNavigationRequest? _requestedTreeNavigation;

    private bool _processingTreeNavigation;

    internal IReadOnlyList<WorkspaceRootNode> RegisteredWorkspaceNodes
    {
        get
        {
            return _workspaceNodes;
        }
    }

    internal Task NavigateTreeItemAsync(object item)
    {
        return RequestTreeNavigationAsync(item);
    }

    private IEnumerable<WorkspaceRootNode> WorkspaceNodes
    {
        get
        {
            return _workspaceNodes;
        }
    }

    internal WorkspaceRootNode? ActiveWorkspaceNode
    {
        get
        {
            return WorkspaceNodes.FirstOrDefault(node => SameWorkspacePath(node.Path, RootDirectory));
        }
    }

    private static bool SameWorkspacePath(string? first, string? second)
    {
        return WorkspacePathComparer.Equals(first, second);
    }

    private string ResolveWorkspaceTitle(string? path)
    {
        if (path is null)
        {
            return Localization.Workspace.DefaultTitle;
        }

        var name = RecentWorkspaces.FirstOrDefault(workspace => SameWorkspacePath(workspace.Path, path))?.Name
            ?? Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return string.IsNullOrEmpty(name) ? path : name;
    }

    [RelayCommand]
    private void ShowApplicationHome()
    {
        _homeNavigationVersion++;
        _requestedTreeNavigation = null;
        _pendingNavigationItem = null;
        _pendingNavigationRoot = null;
        IsAtRoot = true;
        ResetNavigation(false);
        NavigationActivated?.Invoke(this, EventArgs.Empty);
        RequestCatalogRefresh();
    }

    public async Task RenameWorkspaceAsync(RecentWorkspace workspace, string name, CancellationToken cancellationToken = default)
    {
        if (_switching || string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        await RunAsync(() => _workspace.RenameRecentWorkspaceAsync(workspace.Path, name, cancellationToken)).ConfigureAwait(true);
        await ReadRecentsAsync(cancellationToken).ConfigureAwait(true);
    }

    private void UpdateWorkspaceNodes()
    {
        var workspaces = RecentWorkspaces.ToList();
        if (RootDirectory is { } root && workspaces.All(item => !SameWorkspacePath(item.Path, root)))
        {
            workspaces.Add(new(ResolveWorkspaceTitle(root), root, true));
        }

        var existing = WorkspaceNodes.ToDictionary(node => node.Path, WorkspacePathComparer);
        var previousOrder = WorkspaceNodes.Select((node, index) => (node.Path, index))
            .ToDictionary(item => item.Path, item => item.index, WorkspacePathComparer);
        var nodes = new List<WorkspaceRootNode>(workspaces.Count);
        foreach (var workspace in workspaces.OrderBy(item => previousOrder.GetValueOrDefault(item.Path, int.MaxValue)))
        {
            if (!existing.TryGetValue(workspace.Path, out var node))
            {
                node = new(workspace);
            }

            node.Workspace = workspace;
            if (SameWorkspacePath(workspace.Path, RootDirectory))
            {
                node.Groups = Groups;
            }

            node.ApplySearch(NavigationSearch);
            nodes.Add(node);
        }

        _workspaceNodes = nodes;
        UpdateVisibleWorkspaceRoots();
    }

    private void UpdateVisibleWorkspaceRoots()
    {
        var visible = WorkspaceNodes.Where(node => string.IsNullOrWhiteSpace(NavigationSearch)
            || node.Name.Contains(NavigationSearch, StringComparison.OrdinalIgnoreCase)
            || node.Path.Contains(NavigationSearch, StringComparison.OrdinalIgnoreCase) || node.Children.Count > 0)
            .Cast<object>().ToArray();
        Services.WorkspaceNavigationBuilder.Reconcile(NavigationRoots, visible);
    }

    internal Task NavigateBreadcrumbAsync(
        WorkspaceRootNode owner, object item, int tab, ObservedIssue? issue = null, int? taskId = null,
        ObservedReview? review = null)
    {
        return WithNavigationHistoryAsync(async () =>
        {
            var navVersion = ++_taskNavigationVersion;
            var expected = (item as WorkspaceProjectEntry)?.Project?.Registration;
            if (!await ActivateNavigationAsync(item, owner, expected).ConfigureAwait(true)
                || _taskNavigationVersion != navVersion)
            {
                return;
            }

            SelectedProjectTab = tab;
            if (issue is null && taskId is null && review is null)
            {
                ResetIssueDetail();
                ResetTaskDetail();
                ResetReviewDetail();
                return;
            }

            if (expected is null || !SameWorkspacePath(RootDirectory, owner.Path)
                || SelectedProject?.Registration.Identity != expected.Identity
                || SelectedProject.Registration.ProjectStateId != expected.ProjectStateId)
            {
                return;
            }

            if (taskId is { } targetTaskId)
            {
                if (ProjectTasks.All(row => row.Task.Id != targetTaskId))
                {
                    await LoadTaskDataAsync(reuse: true).ConfigureAwait(true);
                    if (_taskNavigationVersion != navVersion
                        || !SameWorkspacePath(RootDirectory, owner.Path)
                        || SelectedProject?.Registration.Identity != expected.Identity
                        || SelectedProject.Registration.ProjectStateId != expected.ProjectStateId)
                    {
                        return;
                    }
                }

                if (ProjectTasks.FirstOrDefault(row => row.Task.Id == targetTaskId) is { } targetTask)
                {
                    OpenTaskDetail(targetTask);
                }

                return;
            }

            if (review is not null)
            {
                var currentReview = SelectedProject?.Reviews?.Reviews.FirstOrDefault(source =>
                    ProjectRows.ReviewIdentity(source) == ProjectRows.ReviewIdentity(review));
                if (currentReview is null)
                {
                    await RefreshSelectedIfDueAsync(expected.Identity, _windowCancellation).ConfigureAwait(true);
                    if (!SameWorkspacePath(RootDirectory, owner.Path) || SelectedProject?.Registration.Identity != expected.Identity
                        || SelectedProject.Registration.ProjectStateId != expected.ProjectStateId)
                    {
                        return;
                    }

                    currentReview = SelectedProject.Reviews?.Reviews.FirstOrDefault(source =>
                        ProjectRows.ReviewIdentity(source) == ProjectRows.ReviewIdentity(review)) ?? review;
                }

                SelectedObservedReview = currentReview;
                ResetIssueDetail();
                ResetTaskDetail();
                ReviewsModel.OpenDetail(currentReview);
                return;
            }

            if (issue is null)
            {
                return;
            }

            SelectedIssue = SelectedProject?.Issues.Issues
                .FirstOrDefault(source => ProjectRows.IssueIdentity(source) == ProjectRows.IssueIdentity(issue));
            if (SelectedIssue is null)
            {
                await RefreshSelectedIfDueAsync(expected.Identity, _windowCancellation).ConfigureAwait(true);
                if (!SameWorkspacePath(RootDirectory, owner.Path) || SelectedProject?.Registration.Identity != expected.Identity
                    || SelectedProject.Registration.ProjectStateId != expected.ProjectStateId)
                {
                    return;
                }

                SelectedIssue = SelectedProject.Issues.Issues
                    .FirstOrDefault(source => ProjectRows.IssueIdentity(source) == ProjectRows.IssueIdentity(issue));
            }

            OpenIssueDetail();
        });
    }

    private async Task<bool> ActivateNavigationAsync(object? item, WorkspaceRootNode? ownerHint = null,
        ProjectRegistration? expectedProject = null)
    {
        var homeNavigationVersion = _homeNavigationVersion;
        if (item is null || _switching)
        {
            return false;
        }

        var owner = ownerHint is not null ? WorkspaceNodes.FirstOrDefault(node => SameWorkspacePath(node.Path, ownerHint.Path))
            : item as WorkspaceRootNode ?? FindNavigationOwner(item);
        if (owner?.Available != true)
        {
            if (owner is not null)
            {
                Status = Localization.Welcome.FolderUnavailable;
            }

            RebuildNavigationRoots();
            return false;
        }

        if (!SameWorkspacePath(owner.Path, _workspace.State.Root))
        {
            _pendingNavigationItem = item;
            _pendingNavigationRoot = owner.Path;
            ShowNavigationPreview(owner, item);
            try
            {
                await OpenFolderAsync(owner.Path, false).ConfigureAwait(true);
            }
            finally
            {
                if (!_processingTreeNavigation && _requestedTreeNavigation is null
                    && ReferenceEquals(_pendingNavigationItem, item))
                {
                    _pendingNavigationItem = null;
                    _pendingNavigationRoot = null;
                }
            }

            if (homeNavigationVersion != _homeNavigationVersion || _processingTreeNavigation || _requestedTreeNavigation is not null
                || !SameWorkspacePath(owner.Path, _workspace.State.Root))
            {
                RebuildNavigationRoots();
                return false;
            }
        }

        switch (item)
        {
            case WorkspaceRootNode:
                ManageWorkspace();
                return true;

            case WorkspaceProjectGroup group when Groups.SelectMany(root => root.AllGroups).FirstOrDefault(candidate =>
                string.Equals(candidate.Key, group.Key, StringComparison.OrdinalIgnoreCase)) is { } currentGroup:
                SelectGroupCore(currentGroup);
                break;

            case WorkspaceProjectEntry project when FindNavigationProject(project, expectedProject) is { } currentProject:
                SelectEntryCore(currentProject);
                break;

            default:
                return false;
        }

        NavigationActivated?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private Task RequestTreeNavigationAsync(object? item)
    {
        if (item is null)
        {
            return Task.CompletedTask;
        }

        var owner = item as WorkspaceRootNode ?? FindNavigationOwner(item);
        if (owner?.Available != true)
        {
            return ActivateNavigationAsync(item, owner);
        }

        if (!_switching && !_processingTreeNavigation && SameWorkspacePath(owner.Path, _workspace.State.Root))
        {
            return ActivateNavigationAsync(item, owner);
        }

        _requestedTreeNavigation = new(owner, item);
        _pendingNavigationRoot = owner.Path;
        _pendingNavigationItem = item;
        ShowNavigationPreview(owner, item);
        return ProcessTreeNavigationAsync();
    }

    private void ShowNavigationPreview(WorkspaceRootNode owner, object item)
    {
        if (IsIssueDetailOpen)
        {
            ResetIssueDetail();
        }

        if (IsReviewDetailOpen && !_openingDirectReview)
        {
            ResetReviewDetail();
        }

        if (IsTaskDetailOpen && !_openingDirectTask)
        {
            ResetTaskDetail();
        }

        WithNavigationSync(() =>
        {
            RootDirectory = owner.Path;
            Title = owner.Name;
            IsAtRoot = false;
            IsOpen = true;
            Groups = owner.Groups;
            SelectedGroup = item switch
            {
                WorkspaceProjectGroup group => Groups.SelectMany(root => root.AllGroups)
                    .FirstOrDefault(candidate => candidate.Key == group.Key),
                WorkspaceProjectEntry entry => WorkspaceNavigationBuilder.FindOwnerGroup(Groups, entry),
                _ => null,
            };
            SelectedEntry = item as WorkspaceProjectEntry;
            SelectedNavigation = item;
            ShowManagement = SelectedEntry is null;
        });

        if (IsAggregateScope)
        {
            ResetAggregateQuery();
        }

        RefreshAggregateScope();
        NavigationActivated?.Invoke(this, EventArgs.Empty);
    }

    private async Task ProcessTreeNavigationAsync()
    {
        if (_processingTreeNavigation || _switching)
        {
            return;
        }

        _processingTreeNavigation = true;
        try
        {
            while (_requestedTreeNavigation is { } request && !_windowCancellation.IsCancellationRequested)
            {
                var homeNavigationVersion = _homeNavigationVersion;
                _requestedTreeNavigation = null;
                if (!SameWorkspacePath(request.Owner.Path, _workspace.State.Root))
                {
                    await OpenFolderAsync(request.Owner.Path, false).ConfigureAwait(true);
                }

                if (homeNavigationVersion != _homeNavigationVersion || _requestedTreeNavigation is not null)
                {
                    continue;
                }

                _pendingNavigationRoot = null;
                _pendingNavigationItem = null;
                if (SameWorkspacePath(request.Owner.Path, _workspace.State.Root))
                {
                    await ActivateNavigationAsync(request.Item, request.Owner).ConfigureAwait(true);
                }
                else
                {
                    ResetNavigation(false);
                    await ApplyOpenedWorkspaceAsync().ConfigureAwait(true);
                }
            }
        }
        finally
        {
            _processingTreeNavigation = false;
        }
    }

    private sealed record TreeNavigationRequest(WorkspaceRootNode Owner, object Item);

    internal WorkspaceRootNode? FindNavigationOwner(object item)
    {
        var active = ActiveWorkspaceNode;
        return active?.Contains(item) == true ? active
            : WorkspaceNodes.FirstOrDefault(node => !ReferenceEquals(node, active) && node.Contains(item));
    }

    private WorkspaceProjectEntry? FindNavigationProject(WorkspaceProjectEntry entry, ProjectRegistration? expected)
    {
        return expected is null ? AllEntries.FirstOrDefault(candidate =>
            string.Equals(candidate.RelativePath, entry.RelativePath, StringComparison.Ordinal))
            : AllEntries.FirstOrDefault(candidate => candidate.Project?.Registration.ProjectStateId == expected.ProjectStateId
                && candidate.Project.Registration.Identity == expected.Identity);
    }
}