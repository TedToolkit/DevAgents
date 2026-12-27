// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Reviews.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    public IReadOnlyList<ManagedReview> Reviews
    {
        get
        {
            return ReviewsModel.Reviews;
        }

        set
        {
            ReviewsModel.Reviews = value;
        }
    }

    public ManagedReview? SelectedReview
    {
        get
        {
            return ReviewsModel.SelectedReview;
        }

        set
        {
            ReviewsModel.SelectedReview = value;
        }
    }

    public string ReviewDiagnostic
    {
        get
        {
            return ReviewsModel.ReviewDiagnostic;
        }

        set
        {
            ReviewsModel.ReviewDiagnostic = value;
        }
    }

    public string ReviewNativeReference
    {
        get
        {
            return ReviewsModel.ReviewNativeReference;
        }
    }

    public string ReviewSearch
    {
        get
        {
            return ReviewsModel.ReviewSearch;
        }

        set
        {
            ReviewsModel.ReviewSearch = value;
        }
    }

    public IReadOnlyList<ManagedReview> VisibleReviews
    {
        get
        {
            return ReviewsModel.VisibleReviews;
        }
    }

    public bool HasVisibleReviews
    {
        get
        {
            return ReviewsModel.HasVisibleReviews;
        }
    }

    private void RefreshProjectReviewRows()
    {
        ReviewsModel.RefreshRows();
    }

    private Task LoadReviewDataAsync(bool reuse = false)
    {
        if (_managedIssueService is null || SelectedProject is not { } selected || _activeProjectPage is not { } page)
        {
            ClearReviewData();
            return Task.CompletedTask;
        }

        var previous = page.Reviews.Value;
        return ReadProjectContentAsync(page, selected.Registration, page.Reviews, nameof(page.Reviews), async () =>
            RetainEquivalentRows(previous,
                await _managedIssueService.ReadReviewsAsync(selected.Registration.Identity, CancellationToken.None).ConfigureAwait(false),
                item => item.Id, ProjectContentJsonContext.Default.ManagedReview, AreReviewsEquivalent), reuse,
            reviews => ReviewsModel.ApplyLoaded(reviews));
    }

    private void ClearReviewData()
    {
        ReviewsModel.Clear();
    }

    private static bool MatchesReview(ManagedReview review, string query)
    {
        return ProjectReviewsViewModel.MatchesReview(review, query);
    }

    private static bool AreReviewsEquivalent(ManagedReview left, ManagedReview right)
    {
        return left.Id == right.Id
            && left.NativeId == right.NativeId
            && left.NativeNumber == right.NativeNumber
            && left.NativeUrl == right.NativeUrl
            && left.CandidateRevisions.SequenceEqual(right.CandidateRevisions, StringComparer.Ordinal);
    }

    private async Task<bool> NavigateToReviewAsync(int id)
    {
        var registration = SelectedProject?.Registration;
        var root = RootDirectory;
        await LoadReviewDataAsync().ConfigureAwait(true);
        if (registration is null || !SamePresentationScope(root, registration)
            || Reviews.FirstOrDefault(review => review.Id == id) is not { } review)
        {
            return false;
        }

        ResetIssueDetail();
        SelectedTask = null;
        SelectedPreparation = null;
        ReviewSearch = "";
        SelectedProjectTab = ProjectTabIndex.REVIEWS;
        SelectedReview = null;
        SelectedReview = review;
        return true;
    }
}