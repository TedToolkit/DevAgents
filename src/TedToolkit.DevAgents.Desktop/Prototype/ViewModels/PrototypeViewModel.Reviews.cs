// -----------------------------------------------------------------------
// <copyright file="PrototypeViewModel.Reviews.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using TedToolkit.DevAgents.Desktop.Prototype.Services;

namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

internal sealed partial class PrototypeViewModel
{
    [ObservableProperty]
    public partial int ReviewTabIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayedReviews), nameof(ReviewCountSummary))]
    public partial string ReviewSearchText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayedReviews), nameof(ReviewReferenceHeader), nameof(ReviewTitleHeader))]
    [NotifyPropertyChangedFor(nameof(ReviewStatusHeader), nameof(ReviewBranchHeader))]
    public partial string ReviewSortColumn { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayedReviews), nameof(ReviewReferenceHeader), nameof(ReviewTitleHeader))]
    [NotifyPropertyChangedFor(nameof(ReviewStatusHeader), nameof(ReviewBranchHeader))]
    public partial bool ReviewSortDescending { get; set; }

    public IReadOnlyList<PrototypeStatusFilter> ReviewStatusFilters { get; } =
        [new("Requested"), new("Reviewing"), new("Review ready"), new("Review published"), new("Failed"),];

    public IEnumerable<PrototypeCodeReview> DisplayedReviews
    {
        get
        {
            var reviews = ScopeReviews.Where(MatchesReview);
            var sorted = ReviewSortColumn switch
            {
                "PR / MR" => reviews.OrderBy(review => review.Reference, StringComparer.OrdinalIgnoreCase),
                "Review" => reviews.OrderBy(review => review.Title, StringComparer.OrdinalIgnoreCase),
                "Status" => reviews.OrderBy(review => review.State, StringComparer.OrdinalIgnoreCase),
                "Target" => reviews.OrderBy(review => review.TargetBranch, StringComparer.OrdinalIgnoreCase),
                _ => null,
            };
            if (sorted is null)
            {
                return reviews;
            }

            return ReviewSortDescending ? sorted.Reverse() : sorted;
        }
    }

    public string ReviewCountSummary
    {
        get
        {
            var visible = DisplayedReviews.Count();
            var count = ScopeReviews.Count();
            return visible == count ? $"{count} reviews" : $"{visible} of {count} reviews";
        }
    }

    public bool HasReviewStatusFilter
    {
        get
        {
            return ReviewStatusFilters.Any(filter => !filter.IsSelected);
        }
    }

    public string ReviewReferenceHeader
    {
        get
        {
            return ReviewSortLabel("PR / MR");
        }
    }

    public string ReviewTitleHeader
    {
        get
        {
            return ReviewSortLabel("Review");
        }
    }

    public string ReviewStatusHeader
    {
        get
        {
            return ReviewSortLabel("Status");
        }
    }

    public string ReviewBranchHeader
    {
        get
        {
            return ReviewSortLabel("Target");
        }
    }

    private void InitializeReviewFilters()
    {
        foreach (var filter in ReviewStatusFilters)
        {
            filter.PropertyChanged += (_, _) => RefreshReviewQuery();
        }
    }

    private void RefreshReviewQuery()
    {
        OnPropertyChanged(nameof(DisplayedReviews));
        OnPropertyChanged(nameof(ReviewCountSummary));
        OnPropertyChanged(nameof(HasReviewStatusFilter));
    }

    private bool MatchesReview(PrototypeCodeReview review)
    {
        if (!ReviewStatusFilters.Any(filter => filter.IsSelected && filter.Name == review.State))
        {
            return false;
        }

        var query = ReviewSearchText?.Trim() ?? "";
        return query.Length == 0 || review.Reference.Contains(query, StringComparison.OrdinalIgnoreCase)
            || review.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
            || review.ProjectName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || review.Author.Contains(query, StringComparison.OrdinalIgnoreCase)
            || review.SourceBranch.Contains(query, StringComparison.OrdinalIgnoreCase)
            || review.TargetBranch.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    private void SelectAllReviewStatuses()
    {
        foreach (var filter in ReviewStatusFilters)
        {
            filter.IsSelected = true;
        }
    }

    [RelayCommand]
    private void ClearReviewStatuses()
    {
        foreach (var filter in ReviewStatusFilters)
        {
            filter.IsSelected = false;
        }
    }

    [RelayCommand]
    private void SortReviews(string column)
    {
        if (ReviewSortColumn == column)
        {
            ReviewSortDescending = !ReviewSortDescending;
            return;
        }

        ReviewSortColumn = column;
        ReviewSortDescending = false;
    }

    private string ReviewSortLabel(string column)
    {
        return ReviewSortColumn == column ? column + (ReviewSortDescending ? " ↓" : " ↑") : column;
    }

    private void RefreshReviewWorkflow()
    {
        SelectedWorkflowGroup = null;
        Workflow = PrototypeReviewWorkflow.Create(ReviewDetails, RuntimeForRole("PR/MR Reviewer"),
            SelectedProject.ReviewPublication.Mode);
        WorkflowGroups = PrototypeWorkflowGroup.Create(Workflow, step => SelectedStep = step, group => SelectedWorkflowGroup = group);
        SelectedStep = ReviewDetails.State == "Requested" ? Workflow[0] : Workflow.First(step => step.Stage == "Review");
    }
}