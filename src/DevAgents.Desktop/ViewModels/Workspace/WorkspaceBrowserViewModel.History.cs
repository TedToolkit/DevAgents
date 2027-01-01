// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.History.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.Input;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private readonly List<NavigationLocation> _navigationHistory = [];

    private int _navigationHistoryIndex = -1;

    private bool _restoringNavigation;

    private int _navigationHistorySuspensions;

    public bool CanNavigateBack
    {
        get
        {
            return !_restoringNavigation && _navigationHistoryIndex > 0;
        }
    }

    public bool CanNavigateForward
    {
        get
        {
            return !_restoringNavigation && _navigationHistoryIndex < _navigationHistory.Count - 1;
        }
    }

    private void RecordNavigation()
    {
        if (_restoringNavigation || _navigationHistorySuspensions > 0 || _applying || _synchronizingNavigation || _switching)
        {
            return;
        }

        var location = CreateCurrentLocation();
        if (_navigationHistoryIndex >= 0 && _navigationHistory[_navigationHistoryIndex] == location)
        {
            return;
        }

        _navigationHistory.RemoveRange(_navigationHistoryIndex + 1, _navigationHistory.Count - _navigationHistoryIndex - 1);
        _navigationHistory.Add(location);
        _navigationHistoryIndex = _navigationHistory.Count - 1;
        NotifyNavigationHistory();
    }

    private void ReplaceCurrentNavigation()
    {
        if (_restoringNavigation || _navigationHistorySuspensions > 0 || _applying || _synchronizingNavigation || _switching)
        {
            return;
        }

        var location = CreateCurrentLocation();
        if (_navigationHistoryIndex < 0 || _navigationHistoryIndex >= _navigationHistory.Count)
        {
            return;
        }

        _navigationHistory[_navigationHistoryIndex] = location;
        NotifyNavigationHistory();
    }

    private void RunWithoutNavigationHistory(Action action)
    {
        _navigationHistorySuspensions++;
        try
        {
            action();
        }
        finally
        {
            _navigationHistorySuspensions--;
        }
    }

    private NavigationLocation CreateCurrentLocation()
    {
        var detailTab = IsTaskDetailOpen ? TaskDetailTab : 0;
        return new(IsAtRoot ? null : RootDirectory, IsAtRoot ? null : SelectedGroup?.Key,
            IsAtRoot ? null : SelectedEntry?.RelativePath, SelectedProjectTab, IsIssueDetailOpen ? IssueDetailSource?.Issue.Url : null,
            IsIssueDetailOpen ? IssueDetailSource?.Issue.Id : null,
            detailTab,
            IsTaskDetailOpen ? SelectedTask?.Task.Id : null,
            IsReviewDetailOpen ? ReviewDetailSource?.PullRequest.Url : null,
            IsReviewDetailOpen ? ReviewDetailSource?.PullRequest.Id : null);
    }

    private void NotifyNavigationHistory()
    {
        OnPropertyChanged(nameof(CanNavigateBack));
        OnPropertyChanged(nameof(CanNavigateForward));
    }

    [RelayCommand]
    private Task NavigateBackAsync()
    {
        return CanNavigateBack ? RestoreNavigationAsync(_navigationHistoryIndex - 1, -1) : Task.CompletedTask;
    }

    [RelayCommand]
    private Task NavigateForwardAsync()
    {
        return CanNavigateForward ? RestoreNavigationAsync(_navigationHistoryIndex + 1, 1) : Task.CompletedTask;
    }

    private async Task RestoreNavigationAsync(int index, int direction)
    {
        if (_switching || _navigationHistorySuspensions > 0)
        {
            return;
        }

        _restoringNavigation = true;
        NotifyNavigationHistory();
        try
        {
            while (index >= 0 && index < _navigationHistory.Count)
            {
                if (await RestoreLocationAsync(_navigationHistory[index]).ConfigureAwait(true))
                {
                    _navigationHistoryIndex = index;
                    return;
                }

                _navigationHistory.RemoveAt(index);
                if (index <= _navigationHistoryIndex)
                {
                    _navigationHistoryIndex--;
                }

                if (direction < 0)
                {
                    index--;
                }
            }

            if (_navigationHistoryIndex >= 0 && _navigationHistoryIndex < _navigationHistory.Count)
            {
                _ = await RestoreLocationAsync(_navigationHistory[_navigationHistoryIndex]).ConfigureAwait(true);
            }
        }
        finally
        {
            _restoringNavigation = false;
            NotifyNavigationHistory();
        }
    }

    private async Task WithNavigationHistoryAsync(Func<Task> navigate)
    {
        _navigationHistorySuspensions++;
        try
        {
            await navigate().ConfigureAwait(true);
        }
        finally
        {
            _navigationHistorySuspensions--;
            RecordNavigation();
        }
    }

    private async Task<bool> RestoreLocationAsync(NavigationLocation location)
    {
        if (location.Root is null)
        {
            ShowApplicationHome();
        }
        else
        {
            if (!SameWorkspacePath(RootDirectory, location.Root))
            {
                if (!WorkspaceNodes.Any(node => node.Available && SameWorkspacePath(node.Path, location.Root)))
                {
                    return false;
                }

                await OpenFolderAsync(location.Root, false).ConfigureAwait(true);
                if (!SameWorkspacePath(RootDirectory, location.Root))
                {
                    return false;
                }
            }

            if (location.EntryPath is { } path)
            {
                if (AllEntries.FirstOrDefault(entry => entry.RelativePath == path) is not { } entry)
                {
                    return false;
                }

                if (IsAtRoot || !ReferenceEquals(SelectedEntry, entry))
                {
                    SelectEntry(entry);
                }
            }
            else if (location.GroupKey is { } key)
            {
                if (Groups.SelectMany(group => group.AllGroups).FirstOrDefault(group => group.Key == key) is not { } selectedGroup)
                {
                    return false;
                }

                if (IsAtRoot || SelectedEntry is not null || !ReferenceEquals(SelectedGroup, selectedGroup))
                {
                    SelectGroup(selectedGroup);
                }
            }
            else if (IsAtRoot || SelectedEntry is not null || SelectedGroup is not null)
            {
                ManageWorkspace();
            }
        }

        SelectedProjectTab = location.Tab;
        if (SelectedProjectTab != location.Tab)
        {
            return false;
        }

        if (location.TaskId is { } taskId)
        {
            if (!await NavigateToResolvedTaskAsync(taskId).ConfigureAwait(true))
            {
                return false;
            }

            TaskDetailTab = location.DetailTab;
            return true;
        }

        if (IsTaskDetailOpen)
        {
            ResetTaskDetail();
        }

        if (location.ReviewUrl is { } reviewUrl)
        {
            if (IsIssueDetailOpen)
            {
                ResetIssueDetail();
            }

            if (!HasConnectedProject || SelectedProject?.Reviews?.Reviews.FirstOrDefault(review =>
                review.PullRequest.Url == reviewUrl && review.PullRequest.Id == location.ReviewNativeId) is not { } reviewSource)
            {
                return false;
            }

            if (IsReviewDetailOpen && ReviewDetailSource?.PullRequest.Url == reviewUrl
                && ReviewDetailSource?.PullRequest.Id == location.ReviewNativeId)
            {
                return true;
            }

            SelectedObservedReview = reviewSource;
            ReviewsModel.OpenDetail(reviewSource);
            return true;
        }

        if (IsReviewDetailOpen)
        {
            ResetReviewDetail();
        }

        if (location.IssueUrl is not { } url)
        {
            if (IsIssueDetailOpen)
            {
                ResetIssueDetail();
            }

            return true;
        }

        if (!HasConnectedProject || SelectedProject?.Issues.Issues.FirstOrDefault(issue => issue.Issue.Url == url
                && issue.Issue.Id == location.IssueId) is not { } source)
        {
            return false;
        }

        if (IsIssueDetailOpen && IssueDetailSource?.Issue.Url == url && IssueDetailSource?.Issue.Id == location.IssueId)
        {
            return true;
        }

        ShowIssueDetail(source.Issue.Id);
        return true;
    }

    private sealed record NavigationLocation(string? Root, string? GroupKey, string? EntryPath, int Tab, Uri? IssueUrl,
        long? IssueId, int DetailTab, int? TaskId, Uri? ReviewUrl = null, long? ReviewNativeId = null);
}