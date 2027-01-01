// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.Breadcrumbs.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    public IReadOnlyList<WorkspaceBreadcrumb> HeaderBreadcrumbs
    {
        get
        {
            if (!Browser.IsViewingWorkspace || Browser.ActiveWorkspaceNode is not { } root)
            {
                return [];
            }

            var crumbs = new List<WorkspaceBreadcrumb>();
            if (Browser.SelectedGroup is { } selectedGroup)
            {
                var ancestors = Browser.GetAncestorGroups(selectedGroup);
                for (var index = 0; index < ancestors.Count; index++)
                {
                    var group = ancestors[index];
                    IEnumerable<object> peers = index == 0 ? Browser.Groups : ancestors[index - 1].Children;
                    crumbs.Add(ScopeChoice(root, group) with { Siblings = () => ReadyChoicesAsync(CreateScopeChoices(root, peers)), });
                }
            }

            if (Browser.SelectedEntry is { } entry)
            {
                crumbs.Add(ScopeChoice(root, entry) with
                {
                    Siblings = () => ReadyChoicesAsync(CreateScopeChoices(root, Browser.SelectedGroup?.Children.AsEnumerable() ?? [])),
                });
            }

            if (ShowReviews)
            {
                crumbs.Add(new(Localization.Nav.Reviews, null, TabIcon(2), IconBrush: TabIconBrush(2)));
            }
            else if (Browser.HasScopeTabs)
            {
                var scope = (object?)Browser.SelectedEntry ?? (object?)Browser.SelectedGroup ?? root;
                var tab = Browser.SelectedProjectTab;
                if (TabLabel(tab) is { } label)
                {
                    var navigate = (Browser.IsIssueDetailOpen, Browser.IsTaskDetailOpen, Browser.IsReviewDetailOpen) switch
                    {
                        (true, _, _) => Browser.CloseIssueDetailCommand,
                        (_, true, _) => Browser.CloseTaskDetailCommand,
                        (_, _, true) => Browser.CloseReviewDetailCommand,
                        _ => null,
                    };
                    crumbs.Add(new(label, navigate, TabIcon(tab),
                        Siblings: () => tab == 0 ? IssueNavigationChoicesAsync(root, scope) : ReadyChoicesAsync(TabChoices(root, scope)),
                        IconBrush: TabIconBrush(tab)));
                }

                if (Browser.IsIssueDetailOpen)
                {
                    crumbs.Add(new(Browser.DetailIssue?.Reference ?? Browser.IssueDetailNativeReference,
                        null, MaterialIconKind.AlertCircleOutline,
                        Siblings: () => IssueChoicesAsync(root, scope),
                        IconBrush: Services.ThemeBrushes.IconCategoryGit));
                }

                if (Browser.IsReviewDetailOpen)
                {
                    crumbs.Add(new(Browser.ReviewDetailReference,
                        null, MaterialIconKind.SourcePull,
                        Siblings: () => ReviewChoicesAsync(root, scope),
                        IconBrush: Services.ThemeBrushes.IconCategoryGit));
                }

                if (Browser.IsTaskDetailOpen)
                {
                    crumbs.Add(new(
                        Browser.TaskDetailReference,
                        new RelayCommand(() =>
                        {
                            if (Browser.SelectedTask is not { } selected)
                            {
                                return;
                            }

                            Browser.TaskDetailTab = Services.TaskStatusPresentation.DefaultDetailTab(selected);
                        }),
                        TabIcon(1),
                        Siblings: () => TaskChoicesAsync(root, scope),
                        IconBrush: Services.ThemeBrushes.IconCategoryExecution));
                    var (detailTab, detailIcon, detailBrush) = Browser.TaskDetailTab switch
                    {
                        1 => (Localization.Tasks.Implementation, MaterialIconKind.CodeBraces,
                            Services.ThemeBrushes.IconCategoryExecution),
                        2 => (Localization.Tasks.AcceptanceCriteria, MaterialIconKind.CheckCircleOutline,
                            Services.ThemeBrushes.IconCategoryExecution),
                        3 => (Localization.Tasks.RelatedWork, MaterialIconKind.SourceBranch,
                            Services.ThemeBrushes.IconCategoryGit),
                        4 => (Localization.Tasks.Workflow, MaterialIconKind.SourceMerge,
                            Services.ThemeBrushes.IconCategoryAi),
                        5 => (Localization.Tasks.Delivery, MaterialIconKind.SourcePull,
                            Services.ThemeBrushes.IconCategoryGit),
                        _ => (Localization.Tasks.Overview, MaterialIconKind.FileDocumentOutline,
                            Services.ThemeBrushes.IconCategoryCode),
                    };
                    crumbs.Add(new(detailTab, null, detailIcon,
                        Siblings: () => ReadyChoicesAsync(TaskDetailTabChoices()),
                        IconBrush: detailBrush));
                }
            }

            if (crumbs.Count > 0)
            {
                crumbs[^1] = crumbs[^1] with { Navigate = null, };
            }

            return crumbs;
        }
    }

    public IReadOnlyList<WorkspaceBreadcrumb> WorkspaceBreadcrumbChoices
    {
        get
        {
            return Browser.RegisteredWorkspaceNodes.Where(root => root.Available).Select(root => ScopeChoice(root, root)).ToArray();
        }
    }

    private WorkspaceBreadcrumb[] CreateScopeChoices(WorkspaceRootNode root, IEnumerable<object> nodes)
    {
        return nodes.Select(item => ScopeChoice(root, item)).ToArray();
    }

    private WorkspaceBreadcrumb ScopeChoice(WorkspaceRootNode root, object scope)
    {
        var navigate = new AsyncRelayCommand(() => Browser.NavigateBreadcrumbAsync(root, scope, 0));
        return scope switch
        {
            WorkspaceRootNode workspace => new(workspace.Name, navigate, MaterialIconKind.FolderOutline,
                Children: () => ReadyChoicesAsync(ScopeChildren(root, workspace, workspace.Groups)), SearchText: workspace.Path,
                IconBrush: Services.ThemeBrushes.IconCategoryWorkspace),
            WorkspaceProjectGroup group => new(group.Name, navigate, group.Icon, group.Avatar,
                Children: () => ReadyChoicesAsync(ScopeChildren(root, group, group.Children)), SearchText: group.Tooltip,
                IconBrush: Services.ThemeBrushes.IconCategoryGit),
            WorkspaceProjectEntry entry => new(entry.DisplayName, navigate, entry.Icon, entry.Avatar,
                Children: entry.Project is not null ? () => ReadyChoicesAsync(TabChoices(root, entry)) : null, SearchText: entry.Tooltip,
                IconBrush: Services.ThemeBrushes.IconCategoryCode),
            _ => throw new ArgumentException("Unknown workspace navigation item.", nameof(scope)),
        };
    }

    private WorkspaceBreadcrumb[] ScopeChildren(WorkspaceRootNode root, object scope, IEnumerable<object> nodes)
    {
        return [IssueTabChoice(root, scope), .. CreateScopeChoices(root, nodes),];
    }

    private WorkspaceBreadcrumb[] TabChoices(WorkspaceRootNode root, object scope)
    {
        var last = scope is WorkspaceProjectEntry ? 4 : 3;
        return [IssueTabChoice(root, scope), .. Enumerable.Range(1, last).Select(tab => new WorkspaceBreadcrumb(TabLabel(tab)!,
            new AsyncRelayCommand(() => Browser.NavigateBreadcrumbAsync(root, scope, tab)), TabIcon(tab),
            Children: tab switch
            {
                1 when scope is WorkspaceProjectEntry => () => TaskChoicesAsync(root, scope),
                2 => () => ReviewChoicesAsync(root, scope),
                _ => null,
            },
            IconBrush: TabIconBrush(tab))),];
    }

    private Task<IReadOnlyList<WorkspaceBreadcrumb>> ReviewChoicesAsync(WorkspaceRootNode root, object scope)
    {
        var entries = scope switch
        {
            WorkspaceProjectEntry project => new[] { project, },
            WorkspaceProjectGroup group => group.AllProjects,
            _ => root.Groups.SelectMany(group => group.AllProjects),
        };
        var snapshots = entries.Where(entry => entry.Project is not null)
            .Select(entry => (Entry: entry, Observation: entry.Project!, entry.DisplayName, entry.FullName, entry.RelativePath))
            .ToArray();
        return Task.Run<IReadOnlyList<WorkspaceBreadcrumb>>(() => snapshots
            .OrderByDescending(snapshot => snapshot.Observation.Reviews?.State == IssueSyncState.Fresh)
            .ThenBy(snapshot => snapshot.RelativePath, StringComparer.Ordinal)
            .SelectMany(snapshot => (snapshot.Observation.Reviews?.Reviews ?? []).Select(review => (Project: snapshot, Review: review)))
            .DistinctBy(item => (item.Review.PullRequest.Url, item.Review.PullRequest.Id))
            .Where(item => item.Review.PullRequest.IsOpen)
            .OrderByDescending(item => item.Review.PullRequest.Number)
            .Select(item =>
            {
                var prefix = item.Project.Observation.Registration.Identity.Provider == RepositoryPlatform.GitLab ? "!" : "#";
                var title = $"{prefix}{item.Review.PullRequest.Number} {item.Review.PullRequest.Title}";
                if (scope is not WorkspaceProjectEntry)
                {
                    title = $"{item.Project.DisplayName} · {title}";
                }

                return new WorkspaceBreadcrumb(title,
                    new AsyncRelayCommand(() => Browser.NavigateBreadcrumbAsync(
                        root, item.Project.Entry, ProjectTabIndex.REVIEWS, review: item.Review)),
                    MaterialIconKind.SourcePull,
                    SearchText: $"{item.Project.FullName ?? item.Project.RelativePath} · {title}",
                    IconBrush: Services.ThemeBrushes.IconCategoryGit);
            }).ToArray());
    }

    private Task<IReadOnlyList<WorkspaceBreadcrumb>> TaskChoicesAsync(WorkspaceRootNode root, object scope)
    {
        var tasks = Browser.ProjectTasks
            .Where(item => !item.IsSample && item.Task.Id > 0)
            .OrderByDescending(item => item.Task.Id)
            .Select(item =>
            {
                var title = $"{item.Task.DisplayReference} {item.Task.Current.Title}";
                var targetScope = (object?)Browser.SelectedEntry ?? scope;
                var status = Services.TaskStatusPresentation.Resolve(item);
                return new WorkspaceBreadcrumb(
                    title,
                    new AsyncRelayCommand(() => Browser.NavigateBreadcrumbAsync(root, targetScope, 1, taskId: item.Task.Id)),
                    Services.TaskStatusPresentation.Icon(status),
                    SearchText: title,
                    IconBrush: Services.TaskStatusPresentation.Brush(status));
            })
            .ToArray();
        return Task.FromResult<IReadOnlyList<WorkspaceBreadcrumb>>(tasks);
    }

    private WorkspaceBreadcrumb[] TaskDetailTabChoices()
    {
        var tabs = new List<WorkspaceBreadcrumb>(6)
        {
            new(Localization.Tasks.Overview, new RelayCommand(() => Browser.TaskDetailTab = TaskDetailTabIndex.OVERVIEW),
                MaterialIconKind.FileDocumentOutline, IconBrush: Services.ThemeBrushes.IconCategoryCode),
            new(Localization.Tasks.Implementation, new RelayCommand(() => Browser.TaskDetailTab = TaskDetailTabIndex.IMPLEMENTATION),
                MaterialIconKind.CodeBraces, IconBrush: Services.ThemeBrushes.IconCategoryExecution),
            new(Localization.Tasks.AcceptanceCriteria,
                new RelayCommand(() => Browser.TaskDetailTab = TaskDetailTabIndex.ACCEPTANCE_CRITERIA),
                MaterialIconKind.CheckCircleOutline, IconBrush: Services.ThemeBrushes.IconCategoryExecution),
            new(Localization.Tasks.RelatedWork, new RelayCommand(() => Browser.TaskDetailTab = TaskDetailTabIndex.RELATED_WORK),
                MaterialIconKind.SourceBranch, IconBrush: Services.ThemeBrushes.IconCategoryGit),
            new(Localization.Tasks.Workflow, new RelayCommand(() => Browser.TaskDetailTab = TaskDetailTabIndex.WORKFLOW),
                MaterialIconKind.SourceMerge, IconBrush: Services.ThemeBrushes.IconCategoryAi),
        };
        if (Browser.HasDeliveryEvidence)
        {
            tabs.Add(new(Localization.Tasks.Delivery,
                new RelayCommand(() => Browser.TaskDetailTab = TaskDetailTabIndex.DELIVERY), MaterialIconKind.SourcePull,
                IconBrush: Services.ThemeBrushes.IconCategoryGit));
        }

        return [.. tabs,];
    }

    private WorkspaceBreadcrumb IssueTabChoice(WorkspaceRootNode root, object scope)
    {
        return new(Localization.Issues.Tab,
            new AsyncRelayCommand(() => Browser.NavigateBreadcrumbAsync(root, scope, ProjectTabIndex.ISSUES)),
            TabIcon(ProjectTabIndex.ISSUES), Children: () => IssueChoicesAsync(root, scope),
            IconBrush: TabIconBrush(ProjectTabIndex.ISSUES));
    }

    private async Task<IReadOnlyList<WorkspaceBreadcrumb>> IssueNavigationChoicesAsync(WorkspaceRootNode root, object scope)
    {
        var issues = await IssueChoicesAsync(root, scope).ConfigureAwait(true);
        return [new(Localization.Issues.Tab,
            new AsyncRelayCommand(() => Browser.NavigateBreadcrumbAsync(root, scope, ProjectTabIndex.ISSUES)),
            TabIcon(ProjectTabIndex.ISSUES), IconBrush: TabIconBrush(ProjectTabIndex.ISSUES)), .. issues,];
    }

    private Task<IReadOnlyList<WorkspaceBreadcrumb>> IssueChoicesAsync(WorkspaceRootNode root, object scope)
    {
        var entries = scope switch
        {
            WorkspaceProjectEntry project => new[] { project, },
            WorkspaceProjectGroup group => group.AllProjects,
            _ => root.Groups.SelectMany(group => group.AllProjects),
        };
        var snapshots = entries.Where(entry => entry.Project is not null)
            .Select(entry => (Entry: entry, Observation: entry.Project!, entry.DisplayName, entry.FullName, entry.RelativePath))
            .ToArray();
        return Task.Run<IReadOnlyList<WorkspaceBreadcrumb>>(() => snapshots
            .OrderByDescending(snapshot => snapshot.Observation.Issues.State == IssueSyncState.Fresh)
            .ThenBy(snapshot => snapshot.RelativePath, StringComparer.Ordinal)
            .SelectMany(snapshot => snapshot.Observation.Issues.Issues.Select(issue => (Project: snapshot, Issue: issue)))
            .DistinctBy(item => (item.Issue.Issue.Url, item.Issue.Issue.Id)).Where(item => item.Issue.Issue.IsOpen)
            .OrderByDescending(item => item.Issue.Issue.Number)
            .Select(item =>
            {
                var title = $"#{item.Issue.Issue.Number} {item.Issue.Issue.Title}";
                if (scope is not WorkspaceProjectEntry)
                {
                    title = $"{item.Project.DisplayName} · {title}";
                }

                return new WorkspaceBreadcrumb(title,
                    new AsyncRelayCommand(() => Browser.NavigateBreadcrumbAsync(root, item.Project.Entry, 0, item.Issue)),
                    MaterialIconKind.AlertCircleOutline, SearchText: $"{item.Project.FullName ?? item.Project.RelativePath} · {title}",
                    IconBrush: Services.ThemeBrushes.IconCategoryGit);
            }).ToArray());
    }

    private static Task<IReadOnlyList<WorkspaceBreadcrumb>> ReadyChoicesAsync(IReadOnlyList<WorkspaceBreadcrumb> choices)
    {
        return Task.FromResult(choices);
    }

    private static string? TabLabel(int tab)
    {
        return tab switch
        {
            0 => Localization.Issues.Tab,
            1 => Localization.Nav.Tasks,
            2 => Localization.Nav.Reviews,
            3 => Localization.ProjectSettings.Tab,
            4 => Localization.Setup.Tab,
            _ => null,
        };
    }

    private static MaterialIconKind TabIcon(int tab)
    {
        return tab switch
        {
            0 => MaterialIconKind.FormatListBulleted,
            1 => MaterialIconKind.ClipboardListOutline,
            2 => MaterialIconKind.SourcePull,
            3 => MaterialIconKind.CogOutline,
            _ => MaterialIconKind.WrenchOutline,
        };
    }

    private static SolidColorBrush? TabIconBrush(int tab)
    {
        return tab switch
        {
            0 => Services.ThemeBrushes.IconCategoryGit,
            1 => Services.ThemeBrushes.IconCategoryExecution,
            2 => Services.ThemeBrushes.IconCategoryGit,
            3 => Services.ThemeBrushes.IconCategoryCode,
            _ => Services.ThemeBrushes.IconCategoryCode,
        };
    }
}