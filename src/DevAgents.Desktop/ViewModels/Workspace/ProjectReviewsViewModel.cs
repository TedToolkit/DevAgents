// -----------------------------------------------------------------------
// <copyright file="ProjectReviewsViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class ProjectReviewsViewModel : ObservableObject
{
    private readonly Func<ProjectObservation?> _getSelectedProject;

    private readonly Func<ProjectPageViewModel?> _getActiveProjectPage;

    private readonly Action _onSearchChanged;

    public ProjectReviewsViewModel(
        Func<ProjectObservation?> getSelectedProject,
        Func<ProjectPageViewModel?> getActiveProjectPage,
        Action onSearchChanged)
    {
        ArgumentNullException.ThrowIfNull(getSelectedProject);
        ArgumentNullException.ThrowIfNull(getActiveProjectPage);
        ArgumentNullException.ThrowIfNull(onSearchChanged);

        _getSelectedProject = getSelectedProject;
        _getActiveProjectPage = getActiveProjectPage;
        _onSearchChanged = onSearchChanged;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleReviews))]
    [NotifyPropertyChangedFor(nameof(HasVisibleReviews))]
    public partial IReadOnlyList<ManagedReview> Reviews { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReviewNativeReference))]
    public partial ManagedReview? SelectedReview { get; set; }

    [ObservableProperty]
    public partial string ReviewDiagnostic { get; set; } = "";

    [ObservableProperty]
    public partial bool IsReviewDetailOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReviewDetailReference))]
    [NotifyPropertyChangedFor(nameof(ReviewDetailNativeReference))]
    public partial ManagedReview? DetailReview { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReviewDetailReference))]
    [NotifyPropertyChangedFor(nameof(ReviewDetailNativeReference))]
    public partial ObservedReview? ReviewDetailSource { get; set; }

    public string ReviewDetailReference
    {
        get
        {
            return DetailReview?.Reference ?? ReviewDetailNativeReference;
        }
    }

    public string ReviewDetailNativeReference
    {
        get
        {
            if (ReviewDetailSource is { PullRequest: { } pr, })
            {
                var number = pr.Number.ToString(CultureInfo.InvariantCulture);
                return _getSelectedProject()?.Registration.Identity.Provider == RepositoryPlatform.GitLab
                    ? $"MR !{number}" : $"PR #{number}";
            }

            if (DetailReview is { } review)
            {
                var number = review.NativeNumber.ToString(CultureInfo.InvariantCulture);
                return _getSelectedProject()?.Registration.Identity.Provider == RepositoryPlatform.GitLab
                    ? $"MR !{number}" : $"PR #{number}";
            }

            return "—";
        }
    }

    public string ReviewNativeReference
    {
        get
        {
            if (SelectedReview is not { } review)
            {
                return "";
            }

            var number = review.NativeNumber.ToString(CultureInfo.InvariantCulture);
            return _getSelectedProject()?.Registration.Identity.Provider == RepositoryPlatform.GitLab
                ? $"MR !{number}" : $"PR #{number}";
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleReviews))]
    [NotifyPropertyChangedFor(nameof(HasVisibleReviews))]
    public partial string ReviewSearch { get; set; } = ReviewQuery.DEFAULT_QUERY;

    public IReadOnlyList<ManagedReview> VisibleReviews
    {
        get
        {
            return _getActiveProjectPage()?.VisibleReviews ?? [];
        }
    }

    public bool HasVisibleReviews
    {
        get
        {
            return VisibleReviews.Count > 0;
        }
    }

    internal void ApplyLoaded(IReadOnlyList<ManagedReview> reviews)
    {
        var selectedId = SelectedReview?.Id;
        Reviews = reviews;
        SelectedReview = Reviews.FirstOrDefault(review => review.Id == selectedId);
        ReviewDiagnostic = "";
        UpdateDetail();
    }

    internal void Clear()
    {
        Reviews = [];
        SelectedReview = null;
        ReviewDiagnostic = "";
        ResetDetail();
    }

    internal void OpenDetail(ObservedReview source)
    {
        var managed = Reviews.FirstOrDefault(review =>
            review.NativeUrl == source.PullRequest.Url && review.NativeId == source.PullRequest.Id);
        ReviewDetailSource = source;
        DetailReview = managed;
        SelectedReview = managed;
        IsReviewDetailOpen = true;
    }

    internal void OpenManagedDetail(ManagedReview managed, ObservedReview? source)
    {
        SelectedReview = managed;
        DetailReview = managed;
        ReviewDetailSource = source;
        IsReviewDetailOpen = true;
    }

    internal void ResetDetail()
    {
        IsReviewDetailOpen = false;
        DetailReview = null;
        ReviewDetailSource = null;
    }

    internal void UpdateDetail()
    {
        if (!IsReviewDetailOpen)
        {
            return;
        }

        if (ReviewDetailSource is { PullRequest: { } pr, })
        {
            var latestSource = _getSelectedProject()?.Reviews?.Reviews.FirstOrDefault(item =>
                item.PullRequest.Url == pr.Url && item.PullRequest.Id == pr.Id);
            if (latestSource is not null)
            {
                ReviewDetailSource = latestSource;
            }

            DetailReview = Reviews.FirstOrDefault(review =>
                review.NativeUrl == pr.Url && review.NativeId == pr.Id);
        }
        else if (DetailReview is { } managed)
        {
            DetailReview = Reviews.FirstOrDefault(review => review.Id == managed.Id) ?? managed;
            ReviewDetailSource ??= _getSelectedProject()?.Reviews?.Reviews.FirstOrDefault(item =>
                item.PullRequest.Url == managed.NativeUrl && item.PullRequest.Id == managed.NativeId);
        }
    }

    internal void RefreshRows()
    {
        if (_getActiveProjectPage() is not { } page)
        {
            return;
        }

        var reviews = page.Reviews.Value ?? [];
        WorkspaceNavigationBuilder.Reconcile(page.VisibleReviews, string.IsNullOrWhiteSpace(ReviewSearch) ? reviews
            : reviews.Where(item => MatchesReview(item, ReviewSearch)).ToArray());
    }

    partial void OnReviewSearchChanged(string value)
    {
        RefreshRows();
        _onSearchChanged();
    }

    partial void OnReviewsChanged(IReadOnlyList<ManagedReview> value)
    {
        RefreshRows();
    }

    internal static bool MatchesReview(ManagedReview review, string query)
    {
        return review.Reference.Contains(query, StringComparison.OrdinalIgnoreCase)
            || review.NativeNumber.ToString(CultureInfo.InvariantCulture).Contains(query, StringComparison.Ordinal)
            || review.NativeUrl.AbsoluteUri.Contains(query, StringComparison.OrdinalIgnoreCase)
            || review.CandidateRevisions.Any(revision => revision.Contains(query, StringComparison.OrdinalIgnoreCase));
    }
}