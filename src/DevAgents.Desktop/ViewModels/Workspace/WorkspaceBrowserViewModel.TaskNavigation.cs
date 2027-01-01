// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.TaskNavigation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;

using Avalonia.Collections;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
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

        if (context.ReviewId is { } reviewId)
        {
            SelectedProjectTab = ProjectTabIndex.REVIEWS;
            await LoadReviewDataAsync().ConfigureAwait(true);
            if (ProjectChatContext?.Project != context.Project)
            {
                return false;
            }

            if (Reviews.FirstOrDefault(item => item.Id == reviewId) is not { } review)
            {
                return false;
            }

            SelectedReview = review;
            return true;
        }

        if (context.TaskId is null && context.PreparationId is null)
        {
            CloseIssueDetail();
            CloseTaskDetail();
            SelectedProjectTab = context.Tab switch
            {
                ChatTabKind.Tasks => 1,
                ChatTabKind.Reviews => 2,
                ChatTabKind.Settings => 3,
                ChatTabKind.Setup => 4,
                _ => 0,
            };
            return true;
        }

        await LoadTaskDataAsync().ConfigureAwait(true);
        if (ProjectChatContext?.Project != context.Project)
        {
            return false;
        }

        if (context.TaskId is { } taskId && ProjectTasks.FirstOrDefault(item => item.Task.Id == taskId) is { } task)
        {
            OpenTaskDetail(task);
            return true;
        }

        var preparation = PreparationRequests.FirstOrDefault(item => item.Request.Id == context.PreparationId);
        if (preparation is null)
        {
            return false;
        }

        var source = ManagedIssues.FirstOrDefault(item => preparation.Request.Sources.Any(selected =>
            selected.IssueId == item.Source.Issue.Id));
        if (source is not null)
        {
            await NavigateToManagedIssueAsync(source.Id).ConfigureAwait(true);
        }

        SelectedPreparation = preparation;
        return true;
    }

    internal async Task<bool> NavigateToAggregateChatScopeAsync(AggregateChatScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (string.IsNullOrWhiteSpace(scope.WorkspacePath))
        {
            IsAtRoot = true;
            ResetNavigation(false);
        }
        else
        {
            if (!SameWorkspacePath(RootDirectory, scope.WorkspacePath))
            {
                await OpenFolderAsync(scope.WorkspacePath, selectSingleProject: false).ConfigureAwait(true);
                if (!SameWorkspacePath(RootDirectory, scope.WorkspacePath))
                {
                    return false;
                }
            }

            if (scope.GroupPath is { } groupPath)
            {
                var group = FindGroup(Groups, groupPath);
                if (group is null)
                {
                    return false;
                }

                SelectGroupCore(group);
            }
            else
            {
                IsAtRoot = false;
                SelectedEntry = null;
                SelectedGroup = null;
                SelectedProject = null;
                SelectedProjectTab = ProjectTabIndex.ISSUES;
            }
        }

        SelectedProjectTab = scope.Tab switch
        {
            ChatTabKind.Tasks => 1,
            ChatTabKind.Reviews => 2,
            ChatTabKind.Settings => 3,
            _ => 0,
        };
        return true;
    }

    private static WorkspaceProjectGroup? FindGroup(IEnumerable<WorkspaceProjectGroup> groups, string namespacePath)
    {
        foreach (var group in groups)
        {
            if (string.Equals(group.NamespacePath, namespacePath, StringComparison.OrdinalIgnoreCase))
            {
                return group;
            }

            if (FindGroup(group.Children.OfType<WorkspaceProjectGroup>(), namespacePath) is { } child)
            {
                return child;
            }
        }

        return null;
    }

    internal async Task<bool> NavigateToActivityTargetAsync(AgentActivityTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!string.IsNullOrWhiteSpace(target.WorkspaceRoot) && !SameWorkspacePath(RootDirectory, target.WorkspaceRoot))
        {
            var isKnownWorkspace = RecentWorkspaces.Any(item => SameWorkspacePath(item.Path, target.WorkspaceRoot))
                || RegisteredWorkspaceNodes.Any(item => SameWorkspacePath(item.Path, target.WorkspaceRoot));
            if (!isKnownWorkspace)
            {
                return false;
            }

            await OpenFolderAsync(target.WorkspaceRoot, selectSingleProject: false).ConfigureAwait(true);
            if (!SameWorkspacePath(RootDirectory, target.WorkspaceRoot))
            {
                return false;
            }
        }

        var project = _workspace.State.Projects.FirstOrDefault(item =>
            item.Registration.Identity == target.Project
            && (target.ProjectStateId == Guid.Empty || item.Registration.ProjectStateId == target.ProjectStateId));
        if (project is null)
        {
            return false;
        }

        SelectProject(project);
        if (!HasConnectedProject && (target.ObjectKind is not null || target.PreparationId is not null))
        {
            return false;
        }

        if (target.ObjectKind == ProjectObjectKind.Issue && target.ObjectId is { } issueId)
        {
            return await NavigateToManagedIssueAsync(issueId).ConfigureAwait(true);
        }

        if (target.ObjectKind == ProjectObjectKind.Task && (target.PreviewTaskId ?? target.ObjectId) is { } taskId)
        {
            return await NavigateToResolvedTaskAsync(taskId).ConfigureAwait(true);
        }

        if (target.ObjectKind == ProjectObjectKind.Review && target.ObjectId is { } reviewId)
        {
            return await NavigateToReviewAsync(reviewId).ConfigureAwait(true);
        }

        if (target.PreparationId is { } preparationId)
        {
            await LoadTaskDataAsync().ConfigureAwait(true);
            if (ProjectChatContext?.Project != target.Project)
            {
                return false;
            }

            var preparation = PreparationRequests.FirstOrDefault(item => item.Request.Id == preparationId);
            if (preparation is null)
            {
                return false;
            }

            var source = ManagedIssues.FirstOrDefault(item => preparation.Request.Sources.Any(selected =>
                selected.IssueId == item.Source.Issue.Id));
            if (source is not null)
            {
                await NavigateToManagedIssueAsync(source.Id).ConfigureAwait(true);
            }

            SelectedPreparation = preparation;
        }

        return true;
    }

    internal Task ReconcileProjectAfterRestartAsync(RepositoryIdentity project, in CancellationToken cancellationToken)
    {
        return _taskService is null
            ? Task.CompletedTask
            : _taskService.ReconcileAfterRestartAsync(project, cancellationToken);
    }

    internal string ChatProjectName(RepositoryIdentity identity)
    {
        return _workspace.State.Projects.FirstOrDefault(item => item.Registration.Identity == identity)
            ?.Registration.LastKnownFullName ?? $"{identity.Provider} #{identity.RepositoryId}";
    }

    internal Bitmap? TryGetProjectAvatar(RepositoryIdentity project)
    {
        return AllEntries.FirstOrDefault(entry => entry.Project?.Registration.Identity == project)?.Avatar;
    }

    internal async Task<bool> NavigateToNativeIssueNumberAsync(RepositoryIdentity identity, int nativeIssueNumber)
    {
        var project = _workspace.State.Projects.FirstOrDefault(item => item.Registration.Identity == identity);
        if (project is null)
        {
            return false;
        }

        SelectProject(project);
        SelectedProjectTab = ProjectTabIndex.ISSUES;
        await LoadManagedIssueDataAsync().ConfigureAwait(true);
        var match = ManagedIssues.FirstOrDefault(item => item.Source.Issue.Number == nativeIssueNumber);
        if (match is null)
        {
            await RefreshAsync(CancellationToken.None).ConfigureAwait(true);
            await LoadManagedIssueDataAsync().ConfigureAwait(true);
            match = ManagedIssues.FirstOrDefault(item => item.Source.Issue.Number == nativeIssueNumber);
        }

        return match is not null && await NavigateToManagedIssueAsync(match.Id).ConfigureAwait(true);
    }
}