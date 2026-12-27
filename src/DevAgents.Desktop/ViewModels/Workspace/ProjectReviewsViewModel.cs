// -----------------------------------------------------------------------
// <copyright file="ProjectReviewsViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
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
    public partial string ReviewSearch { get; set; } = "";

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
    }

    internal void Clear()
    {
        Reviews = [];
        SelectedReview = null;
        ReviewDiagnostic = "";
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