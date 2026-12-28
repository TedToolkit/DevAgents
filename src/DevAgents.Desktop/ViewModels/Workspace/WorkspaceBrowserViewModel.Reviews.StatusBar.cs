// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Reviews.StatusBar.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private static readonly ReviewExecutionStatus[] _reviewStatusDisplayOrder =
    [
        ReviewExecutionStatus.Running,
        ReviewExecutionStatus.Queued,
        ReviewExecutionStatus.ReadyForTriage,
        ReviewExecutionStatus.Publishing,
        ReviewExecutionStatus.Paused,
        ReviewExecutionStatus.Failed,
        ReviewExecutionStatus.Idle,
        ReviewExecutionStatus.Published,
        ReviewExecutionStatus.Cancelled,
    ];

    private readonly Dictionary<(Guid ProjectStateId, int PrNumber), ReviewExecutionStatus> _reviewExecutionStatuses = [];

    private readonly HashSet<Guid> _hydratedReviewSummaryProjects = [];

    private ReviewStatusChoice[] _reviewStatusSummary = [];

    private ReviewStatusChoice[] _activeReviewStatusSummary = [];

    private ReviewStatusChoice[] _archivedReviewStatusSummary = [];

    private ReviewStatusChoice[] _reviewStatusHighlights = [];

    private int _reviewSummaryTotal;

    private int _reviewArchivedTotal;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReviewStatusFilter), nameof(ReviewStatusFilterLabel), nameof(HasReviewSearch))]
    public partial ReviewExecutionStatus? ReviewStatusFilter { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReviewArchiveFilterChip), nameof(ReviewArchiveFilterChipLabel), nameof(HasReviewSearch))]
    public partial TaskArchiveFilter ReviewArchiveFilter { get; set; } = TaskArchiveFilter.All;

    partial void OnReviewStatusFilterChanged(ReviewExecutionStatus? value)
    {
        if (!_resettingReviewScope)
        {
            FilterReviews();
        }
    }

    partial void OnReviewArchiveFilterChanged(TaskArchiveFilter value)
    {
        if (!_resettingReviewScope)
        {
            FilterReviews();
        }
    }

    public bool HasReviewStatusFilter
    {
        get
        {
            return ReviewStatusFilter is not null;
        }
    }

    public string ReviewStatusFilterLabel
    {
        get
        {
            return ReviewStatusFilter is { } status ? ReviewStatusPresentation.Text(status) : "";
        }
    }

    public bool HasReviewArchiveFilterChip
    {
        get
        {
            return ReviewArchiveFilter != TaskArchiveFilter.All;
        }
    }

    public string ReviewArchiveFilterChipLabel
    {
        get
        {
            return ReviewArchiveFilter switch
            {
                TaskArchiveFilter.Active => Localization.Reviews.AllActive,
                TaskArchiveFilter.Archived => Localization.Reviews.Archived,
                _ => "",
            };
        }
    }

    public IReadOnlyList<ReviewStatusChoice> ReviewStatusSummary
    {
        get
        {
            return _reviewStatusSummary;
        }
    }

    public IReadOnlyList<ReviewStatusChoice> ActiveReviewStatusSummary
    {
        get
        {
            return _activeReviewStatusSummary;
        }
    }

    public IReadOnlyList<ReviewStatusChoice> ArchivedReviewStatusSummary
    {
        get
        {
            return _archivedReviewStatusSummary;
        }
    }

    public IReadOnlyList<ReviewStatusChoice> ReviewStatusHighlights
    {
        get
        {
            return _reviewStatusHighlights;
        }
    }

    public bool HasReviewStatusHighlights
    {
        get
        {
            return _reviewStatusHighlights.Length > 0;
        }
    }

    public int ReviewSummaryTotal
    {
        get
        {
            return _reviewSummaryTotal;
        }
    }

    public int ReviewArchivedTotal
    {
        get
        {
            return _reviewArchivedTotal;
        }
    }

    public bool HasActiveReviews
    {
        get
        {
            return _reviewSummaryTotal > 0;
        }
    }

    public bool HasArchivedReviews
    {
        get
        {
            return _reviewArchivedTotal > 0;
        }
    }

    [RelayCommand]
    internal void OpenReviewsView()
    {
        ResetIssueDetail();
        ResetTaskDetail();
        ResetReviewDetail();
        ShowApplicationHome();
        SelectedProjectTab = ProjectTabIndex.REVIEWS;
    }

    [RelayCommand]
    internal void OpenReviewsByStatus(ReviewExecutionStatus status)
    {
        OpenReviewsView();
        _resettingReviewScope = true;
        try
        {
            ReviewArchiveFilter = TaskArchiveFilter.All;
            ReviewStatusFilter = status;
        }
        finally
        {
            _resettingReviewScope = false;
        }

        FilterReviews();
    }

    [RelayCommand]
    internal void OpenActiveReviews()
    {
        OpenReviewsView();
        _resettingReviewScope = true;
        try
        {
            ReviewStatusFilter = null;
            ReviewArchiveFilter = TaskArchiveFilter.Active;
        }
        finally
        {
            _resettingReviewScope = false;
        }

        FilterReviews();
    }

    [RelayCommand]
    internal void OpenArchivedReviews()
    {
        OpenReviewsView();
        _resettingReviewScope = true;
        try
        {
            ReviewStatusFilter = null;
            ReviewArchiveFilter = TaskArchiveFilter.Archived;
        }
        finally
        {
            _resettingReviewScope = false;
        }

        FilterReviews();
    }

    [RelayCommand]
    private void FilterReviewStatus(ReviewExecutionStatus? status)
    {
        ReviewStatusFilter = status == ReviewStatusFilter ? null : status;
    }

    [RelayCommand]
    private void ShowActiveReviewStatuses()
    {
        ReviewStatusFilter = null;
        ReviewArchiveFilter = TaskArchiveFilter.Active;
    }

    [RelayCommand]
    private void ShowArchivedReviewStatuses()
    {
        ReviewStatusFilter = null;
        ReviewArchiveFilter = TaskArchiveFilter.Archived;
    }

    [RelayCommand]
    private void ShowAllReviewStatuses()
    {
        ReviewStatusFilter = null;
        ReviewArchiveFilter = TaskArchiveFilter.All;
    }

    [RelayCommand]
    private void ClearReviewStatusFilter()
    {
        ReviewStatusFilter = null;
    }

    [RelayCommand]
    private void ClearReviewArchiveFilter()
    {
        ReviewArchiveFilter = TaskArchiveFilter.All;
    }

    [RelayCommand]
    private async Task ApplyPrimaryReviewActionAsync(ObservedReview? review)
    {
        if (review is null || _reviewWorkflow is null || ReviewProject(review) is not { } project)
        {
            return;
        }

        var status = ResolveObservedReviewStatus(project.Registration.ProjectStateId, review.PullRequest.Number);
        try
        {
            if (status is ReviewExecutionStatus.Queued or ReviewExecutionStatus.Running)
            {
                await _reviewWorkflow.PauseReviewAsync(project.Registration.Identity, review.PullRequest, CancellationToken.None)
                    .ConfigureAwait(true);
                return;
            }

            await _reviewWorkflow.StartReviewAsync(project.Registration.Identity, review.PullRequest, CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or NotSupportedException)
        {
            ReviewDiagnostic = ex.Message;
        }
    }

    [RelayCommand]
    private async Task SyncReviewSnapshotAsync(ObservedReview? review)
    {
        if (review is null || _reviewWorkflow is null || ReviewProject(review) is not { } project)
        {
            return;
        }

        try
        {
            await _reviewWorkflow.SyncSnapshotRoundAsync(project.Registration.Identity, review.PullRequest, CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or NotSupportedException)
        {
            ReviewDiagnostic = ex.Message;
        }
    }

    [RelayCommand]
    private async Task CancelReviewRowAsync(ObservedReview? review)
    {
        if (review is null || _reviewWorkflow is null || ReviewProject(review) is not { } project)
        {
            return;
        }

        try
        {
            await _reviewWorkflow.CancelReviewAsync(project.Registration.Identity, review.PullRequest, CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            ReviewDiagnostic = ex.Message;
        }
    }

    internal ReviewExecutionStatus ResolveObservedReviewStatus(ObservedReview? review)
    {
        if (review is null || ReviewProject(review) is not { } project)
        {
            return ReviewExecutionStatus.Idle;
        }

        return ResolveObservedReviewStatus(project.Registration.ProjectStateId, review.PullRequest.Number);
    }

    internal void RefreshReviewStatusSummary()
    {
        if (_reviewWorkflow is not null)
        {
            foreach (var summary in _reviewWorkflow.GetExecutionSummaries())
            {
                _reviewExecutionStatuses[(summary.ProjectStateId, summary.PullRequestNumber)] = summary.Status;
            }
        }

        var statuses = new List<ReviewExecutionStatus>();
        if (IsAggregateScope)
        {
            foreach (var project in _workspace.State.Projects)
            {
                var projectStateId = project.Registration.ProjectStateId;
                if (_reviewWorkflow is not null && _hydratedReviewSummaryProjects.Add(projectStateId))
                {
                    _ = LoadProjectReviewSummariesAsync(project.Registration.Identity);
                }

                foreach (var item in project.Reviews?.Reviews ?? [])
                {
                    statuses.Add(ResolveObservedReviewStatus(projectStateId, item.PullRequest.Number));
                }
            }
        }
        else if (SelectedProject is { } selected)
        {
            var projectStateId = selected.Registration.ProjectStateId;
            if (_reviewWorkflow is not null && _hydratedReviewSummaryProjects.Add(projectStateId))
            {
                _ = LoadProjectReviewSummariesAsync(selected.Registration.Identity);
            }

            foreach (var item in selected.Reviews?.Reviews ?? [])
            {
                statuses.Add(ResolveObservedReviewStatus(projectStateId, item.PullRequest.Number));
            }
        }

        var snapshot = StatusSummaryBuilder.Build(
            statuses,
            _reviewStatusDisplayOrder,
            ReviewStatusPresentation.IsArchived,
            ReviewStatusPresentation.IsActiveHighlight,
            static (status, count) => new ReviewStatusChoice(status, count));

        var hadHighlights = _reviewStatusHighlights.Length > 0;
        var previousActiveTotal = _reviewSummaryTotal;
        var previousArchivedTotal = _reviewArchivedTotal;

        _reviewStatusSummary = snapshot.All;
        _activeReviewStatusSummary = snapshot.Active;
        _archivedReviewStatusSummary = snapshot.Archived;
        _reviewStatusHighlights = snapshot.Highlights;
        _reviewSummaryTotal = snapshot.ActiveTotal;
        _reviewArchivedTotal = snapshot.ArchivedTotal;

        OnPropertyChanged(nameof(ReviewStatusSummary));
        OnPropertyChanged(nameof(ActiveReviewStatusSummary));
        OnPropertyChanged(nameof(ArchivedReviewStatusSummary));
        OnPropertyChanged(nameof(ReviewStatusHighlights));

        if (hadHighlights != (_reviewStatusHighlights.Length > 0))
        {
            OnPropertyChanged(nameof(HasReviewStatusHighlights));
        }

        if (previousActiveTotal != snapshot.ActiveTotal)
        {
            OnPropertyChanged(nameof(ReviewSummaryTotal));
            OnPropertyChanged(nameof(HasActiveReviews));
        }

        if (previousArchivedTotal == snapshot.ArchivedTotal)
        {
            return;
        }

        OnPropertyChanged(nameof(ReviewArchivedTotal));
        OnPropertyChanged(nameof(HasArchivedReviews));
    }

    private ReviewExecutionStatus ResolveObservedReviewStatus(in Guid projectStateId, int pullRequestNumber)
    {
        return projectStateId != Guid.Empty
            && _reviewExecutionStatuses.TryGetValue((projectStateId, pullRequestNumber), out var status)
            ? status
            : ReviewExecutionStatus.Idle;
    }

    private IReadOnlyList<ObservedReview> ApplyReviewStatusFilter(IReadOnlyList<ObservedReview> rows)
    {
        if (ReviewStatusFilter is { } statusFilter)
        {
            return rows.Where(item => ResolveObservedReviewStatus(item) == statusFilter).ToArray();
        }

        return ReviewArchiveFilter switch
        {
            TaskArchiveFilter.Active =>
                rows.Where(item => !ReviewStatusPresentation.IsArchived(ResolveObservedReviewStatus(item))).ToArray(),
            TaskArchiveFilter.Archived =>
                rows.Where(item => ReviewStatusPresentation.IsArchived(ResolveObservedReviewStatus(item))).ToArray(),
            _ => rows,
        };
    }

    private async Task LoadProjectReviewSummariesAsync(RepositoryIdentity project)
    {
        if (_reviewWorkflow is null)
        {
            return;
        }

        try
        {
            var summaries = await _reviewWorkflow.LoadProjectSummariesAsync(project, CancellationToken.None)
                .ConfigureAwait(true);
            foreach (var summary in summaries)
            {
                _reviewExecutionStatuses[(summary.ProjectStateId, summary.PullRequestNumber)] = summary.Status;
            }

            RefreshReviewStatusSummary();
            ReviewsModel.RefreshRows();
            if (ReviewStatusFilter is not null || ReviewArchiveFilter != TaskArchiveFilter.All)
            {
                FilterReviews();
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            // Keep existing cached statuses if disk read fails.
        }
    }

    private void OnReviewWorkflowChanged(object? sender, ReviewWorkflowChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _reviewExecutionStatuses[(args.ProjectStateId, args.PullRequestNumber)] = args.Status;
            RefreshReviewStatusSummary();
            ReviewsModel.RefreshRows();
            if (ReviewStatusFilter is null && ReviewArchiveFilter == TaskArchiveFilter.All)
            {
                return;
            }

            FilterReviews();
        });
    }
}