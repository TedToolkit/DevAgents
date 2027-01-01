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

    private readonly Dictionary<Guid, ReviewObservation?> _hydratedReviewSummaryProjects = [];

    public StatusFilterViewModel<ReviewExecutionStatus> ReviewFilter { get; }

    private void ReviewFilterChanged()
    {
        ResetSelection(ProjectTabIndex.REVIEWS);
        OnPropertyChanged(nameof(HasReviewSearch));
        if (_resettingReviewScope)
        {
            return;
        }

        FilterReviews();
    }

    [ObservableProperty]
    public partial StatusSummarySnapshot<ReviewStatusChoice> ReviewSummary { get; private set; } =
        new([], [], [], [], 0, 0);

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
        OpenReviews(ArchiveFilter.All, status);
    }

    [RelayCommand]
    internal void OpenActiveReviews()
    {
        OpenReviews(ArchiveFilter.Active);
    }

    [RelayCommand]
    internal void OpenArchivedReviews()
    {
        OpenReviews(ArchiveFilter.Archived);
    }

    private void OpenReviews(ArchiveFilter archive, ReviewExecutionStatus? status = null)
    {
        OpenReviewsView();
        _resettingReviewScope = true;
        try
        {
            ReviewFilter.Set(archive, status);
        }
        finally
        {
            _resettingReviewScope = false;
        }

        FilterReviews();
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
            if (ReviewTransitions.Allows(status, LifecycleTrigger.Pause))
            {
                await _reviewWorkflow.PauseReviewAsync(project.Registration.Identity, review.PullRequest, CancellationToken.None)
                    .ConfigureAwait(true);
                return;
            }

            if (ReviewTransitions.StartTrigger(status) is null)
            {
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
                UpdateReviewStatus(summary.ProjectStateId, summary.PullRequestNumber, summary.Status);
            }
        }

        var statuses = new List<ReviewExecutionStatus>();
        var projects = (IsAggregateScope, SelectedProject) switch
        {
            (true, _) => _workspace.State.Projects,
            (false, { } selected) => [selected,],
            _ => [],
        };
        foreach (var project in projects)
        {
            var projectStateId = project.Registration.ProjectStateId;
            if (_reviewWorkflow is not null && (!_hydratedReviewSummaryProjects.TryGetValue(projectStateId, out var loaded)
                || !ReferenceEquals(loaded, project.Reviews)))
            {
                _hydratedReviewSummaryProjects[projectStateId] = project.Reviews;
                _ = LoadProjectReviewSummariesAsync(project.Registration.Identity);
            }

            foreach (var item in project.Reviews?.Reviews ?? [])
            {
                statuses.Add(ResolveObservedReviewStatus(projectStateId, item.PullRequest.Number));
            }
        }

        ReviewSummary = StatusSummaryBuilder.Build(
            statuses,
            _reviewStatusDisplayOrder,
            ReviewStatusPresentation.IsArchived,
            ReviewStatusPresentation.IsActiveHighlight,
            static (status, count) => new ReviewStatusChoice(status, count));
    }

    private void UpdateReviewStatus(Guid projectStateId, int number, ReviewExecutionStatus status)
    {
        if (ResolveObservedReviewStatus(projectStateId, number) == status)
        {
            return;
        }

        _reviewExecutionStatuses[(projectStateId, number)] = status;
        if (SelectedProjectTab != ProjectTabIndex.REVIEWS || SelectedCount == 0
            || !VisibleObservedReviews.Any(review => review.PullRequest.Number == number
                && ReviewProject(review)?.Registration.ProjectStateId == projectStateId && IsRowSelected(review)))
        {
            return;
        }

        SelectionRevision++;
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
        return ReviewFilter.HasFilter
            ? rows.Where(item => ReviewFilter.Matches(ResolveObservedReviewStatus(item))).ToArray()
            : rows;
    }

    private void RefreshReviewStatusDisplay()
    {
        RefreshReviewStatusSummary();
        ReviewsModel.RefreshRows();
        if (!ReviewFilter.HasFilter)
        {
            return;
        }

        FilterReviews();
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
                UpdateReviewStatus(summary.ProjectStateId, summary.PullRequestNumber, summary.Status);
            }

            RefreshReviewStatusDisplay();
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
            UpdateReviewStatus(args.ProjectStateId, args.PullRequestNumber, args.Status);
            RefreshReviewStatusDisplay();
        });
    }
}