// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Reviews.StatusBar.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Threading;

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

    internal void RefreshReviewStatusSummary()
    {
        if (_reviewWorkflow is not null)
        {
            foreach (var summary in _reviewWorkflow.GetExecutionSummaries())
            {
                _reviewExecutionStatuses[(summary.ProjectStateId, summary.PullRequestNumber)] = summary.Status;
            }
        }

        var counts = new Dictionary<ReviewExecutionStatus, int>();
        var activeTotal = 0;
        var archivedTotal = 0;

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
                    var status = ResolveObservedReviewStatus(projectStateId, item.PullRequest.Number);
                    counts[status] = counts.GetValueOrDefault(status) + 1;
                    if (ReviewStatusPresentation.IsArchived(status))
                    {
                        archivedTotal++;
                    }
                    else
                    {
                        activeTotal++;
                    }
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
                var status = ResolveObservedReviewStatus(projectStateId, item.PullRequest.Number);
                counts[status] = counts.GetValueOrDefault(status) + 1;
                if (ReviewStatusPresentation.IsArchived(status))
                {
                    archivedTotal++;
                }
                else
                {
                    activeTotal++;
                }
            }
        }

        var summaryList = new ReviewStatusChoice[_reviewStatusDisplayOrder.Length];
        var activeList = new List<ReviewStatusChoice>(7);
        var archivedList = new List<ReviewStatusChoice>(2);
        var highlights = new List<ReviewStatusChoice>(4);

        for (var i = 0; i < _reviewStatusDisplayOrder.Length; i++)
        {
            var status = _reviewStatusDisplayOrder[i];
            var choice = new ReviewStatusChoice(status, counts.GetValueOrDefault(status));
            summaryList[i] = choice;
            if (ReviewStatusPresentation.IsArchived(status))
            {
                archivedList.Add(choice);
            }
            else
            {
                activeList.Add(choice);
            }

            if (choice.Count > 0 && ReviewStatusPresentation.IsActiveHighlight(status))
            {
                highlights.Add(choice);
            }
        }

        var hadHighlights = _reviewStatusHighlights.Length > 0;
        var previousActiveTotal = _reviewSummaryTotal;
        var previousArchivedTotal = _reviewArchivedTotal;

        _reviewStatusSummary = summaryList;
        _activeReviewStatusSummary = activeList.ToArray();
        _archivedReviewStatusSummary = archivedList.ToArray();
        _reviewStatusHighlights = highlights.ToArray();
        _reviewSummaryTotal = activeTotal;
        _reviewArchivedTotal = archivedTotal;

        OnPropertyChanged(nameof(ReviewStatusSummary));
        OnPropertyChanged(nameof(ActiveReviewStatusSummary));
        OnPropertyChanged(nameof(ArchivedReviewStatusSummary));
        OnPropertyChanged(nameof(ReviewStatusHighlights));

        if (hadHighlights != (_reviewStatusHighlights.Length > 0))
        {
            OnPropertyChanged(nameof(HasReviewStatusHighlights));
        }

        if (previousActiveTotal != activeTotal)
        {
            OnPropertyChanged(nameof(ReviewSummaryTotal));
            OnPropertyChanged(nameof(HasActiveReviews));
        }

        if (previousArchivedTotal == archivedTotal)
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
        });
    }
}