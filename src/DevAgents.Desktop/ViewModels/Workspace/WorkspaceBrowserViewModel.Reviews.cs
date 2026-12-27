// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Reviews.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleReviews))]
    [NotifyPropertyChangedFor(nameof(HasVisibleReviews))]
    public partial IReadOnlyList<ManagedReview> Reviews { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReviewNativeReference))]
    public partial ManagedReview? SelectedReview { get; set; }

    [ObservableProperty]
    public partial string ReviewDiagnostic { get; set; } = "";

    public string ReviewNativeReference
    {
        get
        {
            if (SelectedReview is not { } review)
            {
                return "";
            }

            var number = review.NativeNumber.ToString(CultureInfo.InvariantCulture);
            return SelectedProject?.Registration.Identity.Provider == RepositoryPlatform.GitLab
                ? $"MR !{number}" : $"PR #{number}";
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleReviews))]
    [NotifyPropertyChangedFor(nameof(HasVisibleReviews))]
    public partial string ReviewSearch { get; set; } = "";

    partial void OnReviewSearchChanged(string value)
    {
        RefreshProjectReviewRows();
        RefreshAggregateReviewFilter();
    }

    partial void OnReviewsChanged(IReadOnlyList<ManagedReview> value)
    {
        RefreshProjectReviewRows();
    }

    private void RefreshProjectReviewRows()
    {
        if (_activeProjectPage is not { } page)
        {
            return;
        }

        var reviews = page.Reviews.Value ?? [];
        WorkspaceNavigationBuilder.Reconcile(page.VisibleReviews, string.IsNullOrWhiteSpace(ReviewSearch) ? reviews
            : reviews.Where(item => MatchesReview(item, ReviewSearch)).ToArray());
    }

    public IReadOnlyList<ManagedReview> VisibleReviews
    {
        get
        {
            return _activeProjectPage?.VisibleReviews ?? [];
        }
    }

    private static bool MatchesReview(ManagedReview review, string query)
    {
        return review.Reference.Contains(query, StringComparison.OrdinalIgnoreCase)
            || review.NativeNumber.ToString(CultureInfo.InvariantCulture).Contains(query, StringComparison.Ordinal)
            || review.NativeUrl.AbsoluteUri.Contains(query, StringComparison.OrdinalIgnoreCase)
            || review.CandidateRevisions.Any(revision => revision.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    public bool HasVisibleReviews
    {
        get
        {
            return VisibleReviews.Count > 0;
        }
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
                item => item.Id, ProjectContentJsonContext.Default.ManagedReview), reuse,
            reviews =>
            {
                var selectedId = SelectedReview?.Id;
                Reviews = reviews;
                SelectedReview = Reviews.FirstOrDefault(review => review.Id == selectedId);
                ReviewDiagnostic = "";
            });
    }

    private void ClearReviewData()
    {
        Reviews = [];
        SelectedReview = null;
        ReviewDiagnostic = "";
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