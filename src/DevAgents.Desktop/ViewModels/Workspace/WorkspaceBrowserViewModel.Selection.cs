// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Selection.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    /// <summary>Only the active list owns a selection. Changing tabs ends it.</summary>
    private readonly HashSet<RowIdentity> _selectedRows = [];

    private readonly HashSet<RowIdentity> _matchingRows = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedCount))]
    [NotifyPropertyChangedFor(nameof(HasMatches))]
    [NotifyPropertyChangedFor(nameof(AllSelected))]
    public partial int SelectionRevision { get; private set; }

    public int SelectedCount
    {
        get
        {
            return _selectedRows.Count;
        }
    }

    public bool HasMatches
    {
        get
        {
            return _matchingRows.Count > 0;
        }
    }

    public bool? AllSelected
    {
        get
        {
            if (SelectedCount == 0)
            {
                return false;
            }

            return SelectedCount == _matchingRows.Count ? true : null;
        }
    }

    private RowIdentity? IdentityFor(object row)
    {
        // Inactive lists can still have bound rows with the same project and numeric ID.
        if (SelectedProjectTab == ProjectTabIndex.ISSUES && row is ObservedIssue issue)
        {
            var owner = IssueProject(issue)?.Registration;
            return new(owner?.Identity, owner?.ProjectStateId, issue.Issue.Id);
        }

        if (SelectedProjectTab == ProjectTabIndex.REVIEWS && row is ObservedReview review)
        {
            var owner = ReviewProject(review)?.Registration;
            return new(owner?.Identity, owner?.ProjectStateId, review.PullRequest.Id);
        }

        return SelectedProjectTab == ProjectTabIndex.TASKS && SelectionKey(row) is { } key
            ? new(key.Project, key.ProjectStateId, key.TaskId) : null;
    }

    internal bool IsRowSelected(object row)
    {
        return IdentityFor(row) is { } key && _selectedRows.Contains(key);
    }

    private bool CanUseCachedRows(int tab)
    {
        // Cached rows can still belong to the previous query until the filter publishes.
        var work = tab switch
        {
            ProjectTabIndex.ISSUES => _activeProjectPage?.FilterWork ?? _issueFilterWork,
            ProjectTabIndex.REVIEWS => _activeProjectPage?.ReviewFilterWork ?? _reviewFilterWork,
            ProjectTabIndex.TASKS when IsAggregateScope => _aggregateTaskFilterWork,
            _ => Task.CompletedTask,
        };
        return work.IsCompletedSuccessfully;
    }

    private void ReconcileCachedSelection(int tab)
    {
        if (CanUseCachedRows(tab))
        {
            ReconcileSelection(tab);
        }
        else
        {
            ResetSelection(tab);
        }
    }

    private void ReconcileSelection(int tab)
    {
        if (SelectedProjectTab != tab)
        {
            return;
        }

        IEnumerable<object> rows = tab switch
        {
            ProjectTabIndex.ISSUES => VisibleIssues,
            ProjectTabIndex.REVIEWS => VisibleObservedReviews,
            ProjectTabIndex.TASKS when IsAggregateScope => VisibleAggregateTasks,
            ProjectTabIndex.TASKS => VisibleProjectTasks,
            _ => [],
        };
        _matchingRows.Clear();
        foreach (var row in rows)
        {
            if (IdentityFor(row) is { } key)
            {
                _matchingRows.Add(key);
            }
        }

        _selectedRows.IntersectWith(_matchingRows);
        NotifySelectionChanged();
    }

    private void ResetSelection(int tab, bool invalidateMatches = true)
    {
        if (SelectedProjectTab != tab)
        {
            return;
        }

        if (invalidateMatches)
        {
            _matchingRows.Clear();
        }

        ClearSelection();
    }

    [RelayCommand]
    private void ClearSelection()
    {
        _selectedRows.Clear();
        if (PreparationSelection.Count > 0)
        {
            PreparationSelection = [];
        }

        SelectionRevision++;
    }

    [RelayCommand]
    private void ToggleAll()
    {
        if (AllSelected == true)
        {
            ClearSelection();
            return;
        }

        _selectedRows.UnionWith(_matchingRows);
        NotifySelectionChanged();
    }

    private void NotifySelectionChanged()
    {
        RefreshPreparationSelection();
        SelectionRevision++;
    }

    private void RefreshPreparationSelection()
    {
        if (SelectedProjectTab != ProjectTabIndex.ISSUES || (_selectedRows.Count == 0 && PreparationSelection.Count == 0))
        {
            return;
        }

        var eligible = VisibleIssues.Where(issue => IsRowSelected(issue)).DistinctBy(IdentityFor)
            .Where(issue => !PreparationFor(issue).Disabled).ToArray();
        if (eligible.SequenceEqual(PreparationSelection))
        {
            return;
        }

        PreparationSelection = eligible;
    }

    public void SetIssueChecked(ObservedIssue issue, bool isChecked)
    {
        if (SelectedProjectTab != ProjectTabIndex.ISSUES || IdentityFor(issue) is not { } key)
        {
            return;
        }

        if (!_matchingRows.Contains(key))
        {
            if (!CanUseCachedRows(ProjectTabIndex.ISSUES))
            {
                return;
            }

            ReconcileSelection(ProjectTabIndex.ISSUES);
            if (!_matchingRows.Contains(key))
            {
                return;
            }
        }

        if (_selectedRows.Contains(key) == isChecked)
        {
            return;
        }

        ToggleMatchingRow(key);
    }

    [RelayCommand]
    private void ToggleRow(object row)
    {
        if (IdentityFor(row) is not { } key || !_matchingRows.Contains(key))
        {
            return;
        }

        ToggleMatchingRow(key);
    }

    private void ToggleMatchingRow(in RowIdentity key)
    {
        if (!_selectedRows.Add(key))
        {
            _selectedRows.Remove(key);
        }

        NotifySelectionChanged();
    }

    private readonly record struct RowIdentity(RepositoryIdentity? Project, Guid? State, long Id);
}