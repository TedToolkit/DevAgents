// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Navigation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private static StringComparer WorkspacePathComparer { get; } = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private IReadOnlyList<WorkspaceRootNode> _workspaceNodes = [];

    private object? _pendingNavigationItem;

    private string? _pendingNavigationRoot;

    internal IReadOnlyList<WorkspaceRootNode> RegisteredWorkspaceNodes
    {
        get
        {
            return _workspaceNodes;
        }
    }

    internal Task NavigateTreeItemAsync(object item)
    {
        return ActivateNavigationAsync(item);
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

    internal Task NavigateBreadcrumbAsync(WorkspaceRootNode owner, object item, int tab, ObservedIssue? issue = null)
    {
        return WithNavigationHistoryAsync(async () =>
        {
            var expected = (item as WorkspaceProjectEntry)?.Project?.Registration;
            if (!await ActivateNavigationAsync(item, owner, expected).ConfigureAwait(true))
            {
                return;
            }

            SelectedProjectTab = tab;
            if (issue is null || expected is null || !SameWorkspacePath(RootDirectory, owner.Path)
                || SelectedProject?.Registration.Identity != expected.Identity
                || SelectedProject.Registration.ProjectStateId != expected.ProjectStateId)
            {
                return;
            }

            SelectedIssue = SelectedProject?.Issues.Issues.FirstOrDefault(source => IssueIdentity(source) == IssueIdentity(issue));
            if (SelectedIssue is null)
            {
                await RefreshSelectedIfDueAsync(expected.Identity).ConfigureAwait(true);
                if (!SameWorkspacePath(RootDirectory, owner.Path) || SelectedProject?.Registration.Identity != expected.Identity
                    || SelectedProject.Registration.ProjectStateId != expected.ProjectStateId)
                {
                    return;
                }

                SelectedIssue = SelectedProject.Issues.Issues.FirstOrDefault(source => IssueIdentity(source) == IssueIdentity(issue));
            }

            OpenIssueDetail();
        });
    }

    private async Task<bool> ActivateNavigationAsync(object? item, WorkspaceRootNode? ownerHint = null,
        ProjectRegistration? expectedProject = null)
    {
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

        if (!SameWorkspacePath(owner.Path, RootDirectory))
        {
            _pendingNavigationItem = item;
            _pendingNavigationRoot = owner.Path;
            try
            {
                await OpenFolderAsync(owner.Path, false).ConfigureAwait(true);
            }
            finally
            {
                _pendingNavigationItem = null;
                _pendingNavigationRoot = null;
            }

            if (!SameWorkspacePath(owner.Path, RootDirectory))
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

    private WorkspaceRootNode? FindNavigationOwner(object item)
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