// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Reviews.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Collections;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private readonly AvaloniaList<ObservedReview> _aggregateReviewRows = [];

    private bool _resettingReviewScope;

    private bool _updatingReviewQuery;

    private bool _openingDirectReview;

    private long _reviewFilterGeneration;

    internal Task AggregateReviewFilterWork { get; private set; } = Task.CompletedTask;

    [ObservableProperty]
    public partial int OpenReviewCount { get; private set; }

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

    public bool IsReviewDetailOpen
    {
        get
        {
            return ReviewsModel.IsReviewDetailOpen;
        }

        set
        {
            ReviewsModel.IsReviewDetailOpen = value;
        }
    }

    public ManagedReview? DetailReview
    {
        get
        {
            return ReviewsModel.DetailReview;
        }

        set
        {
            ReviewsModel.DetailReview = value;
        }
    }

    public ObservedReview? ReviewDetailSource
    {
        get
        {
            return ReviewsModel.ReviewDetailSource;
        }

        set
        {
            ReviewsModel.ReviewDetailSource = value;
        }
    }

    public string ReviewDetailReference
    {
        get
        {
            return ReviewsModel.ReviewDetailReference;
        }
    }

    public string ReviewDetailNativeReference
    {
        get
        {
            return ReviewsModel.ReviewDetailNativeReference;
        }
    }

    public ProjectObservation? ReviewDetailProject
    {
        get
        {
            return ReviewDetailSource is { } source ? ReviewProject(source) : SelectedProject;
        }
    }

    public Uri? ReviewDetailSourceBranchUrl
    {
        get
        {
            return ReviewBranchUrl.Build(ReviewDetailSource?.PullRequest, ReviewDetailProject, isSourceBranch: true);
        }
    }

    public Uri? ReviewDetailTargetBranchUrl
    {
        get
        {
            return ReviewBranchUrl.Build(ReviewDetailSource?.PullRequest, ReviewDetailProject, isSourceBranch: false);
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
            var previous = ReviewsModel.ReviewSearch;
            if (string.Equals(previous, value, StringComparison.Ordinal))
            {
                return;
            }

            ReviewsModel.ReviewSearch = value;
            OnReviewSearchChanged(previous, value);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReviewSearch))]
    public partial string ReviewQueryText { get; set; } = "";

    partial void OnReviewQueryTextChanged(string value)
    {
        if (_updatingReviewQuery)
        {
            return;
        }

        _updatingReviewQuery = true;
        try
        {
            ReviewSearch = StructuredQueryEngine.Compose(ReviewQueryChips, value);
        }
        finally
        {
            _updatingReviewQuery = false;
        }
    }

    [ObservableProperty]
    public partial IReadOnlyList<QueryOption> ReviewQueryOptions { get; set; } = ReviewQuery.Options(null);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReviewSearch))]
    public partial IReadOnlyList<QueryChip> ReviewQueryChips { get; set; } = ReviewQuery.Engine.Chips(ReviewQuery.DEFAULT_QUERY,
        ReviewQuery.Options(null), true);

    [ObservableProperty]
    public partial string ReviewStatus { get; set; } = "";

    [ObservableProperty]
    public partial ObservedReview? SelectedObservedReview { get; set; }

    public bool HasReviewSearch
    {
        get
        {
            return !string.IsNullOrEmpty(ReviewSearch)
                || ReviewQueryChips.Count > 0
                || !string.IsNullOrEmpty(ReviewQueryText)
                || ReviewFilter.HasFilter;
        }
    }

    public AvaloniaList<ObservedReview> VisibleObservedReviews
    {
        get
        {
            return _activeProjectPage?.ReviewRows ?? _aggregateReviewRows;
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

    private void ApplyReviewOptions(IReadOnlyList<QueryOption> options)
    {
        if (ReviewQueryOptions.SequenceEqual(options))
        {
            return;
        }

        ReviewQueryOptions = options;
        var updated = ReviewQuery.Engine.RefreshChips(ReviewSearch, ReviewQueryOptions, ReviewQueryChips);
        if (ReviewQueryChips.SequenceEqual(updated))
        {
            return;
        }

        ReviewQueryChips = updated;
    }

    private void OnReviewSearchChanged(string previous, string value)
    {
        if (!ReviewQuery.Search.HasSameCriteria(previous, value))
        {
            ResetSelection(ProjectTabIndex.REVIEWS);
        }

        if (!_updatingReviewQuery)
        {
            SetReviewQuery(value, true);
        }

        if (!_resettingReviewScope)
        {
            if (_activeProjectPage is { } page)
            {
                page.ReviewSearch = ReviewSearch;
            }
            else
            {
                _aggregateReviewQueries[CurrentSettingsScope()] = ReviewSearch;
            }
        }

        OnPropertyChanged(nameof(HasReviewSearch));
        FilterReviews();
    }

    internal void CommitCompletedReviewQuery()
    {
        SetReviewQuery(ReviewSearch, false);
    }

    internal void ClearReviewQuery()
    {
        _resettingReviewScope = true;
        try
        {
            ReviewFilter.Set(ArchiveFilter.All);
        }
        finally
        {
            _resettingReviewScope = false;
        }

        SetReviewQuery("", true);
        FilterReviews();
    }

    public void RemoveReviewQueryChip(QueryChip chip)
    {
        SetReviewQuery(StructuredQueryEngine.Compose(ReviewQueryChips.Where(item => item != chip), ReviewQueryText), false);
    }

    private void SetReviewQuery(string query, bool commitTrailing)
    {
        _updatingReviewQuery = true;
        try
        {
            ReviewSearch = ReviewQuery.Engine.Normalize(query, commitTrailing);
            var chips = ReviewQuery.Engine.Chips(ReviewSearch, ReviewQueryOptions, commitTrailing);
            if (!ReviewQueryChips.SequenceEqual(chips))
            {
                ReviewQueryChips = chips;
            }

            ReviewQueryText = StructuredQueryEngine.Draft(ReviewSearch, chips);
        }
        finally
        {
            _updatingReviewQuery = false;
        }
    }

    [RelayCommand]
    private void ApplyReviewSearch()
    {
        SetReviewQuery(ReviewSearch, true);
        FilterReviews();
    }

    private void FilterReviews()
    {
        if (_resettingReviewScope)
        {
            return;
        }

        var aggregate = IsAggregateScope;
        var page = aggregate ? null : _activeProjectPage;
        var singleSource = aggregate ? null : SelectedProject?.Reviews?.Reviews ?? Array.Empty<ObservedReview>();
        var sources = aggregate
            ? _scopeProjects.Select(project => project.Observation.Reviews?.Reviews ?? Array.Empty<ObservedReview>()).ToArray()
            : null;
        var managed = Reviews;
        var query = ReviewSearch;
        var login = HeaderConnection?.Connection.LastKnownLogin;
        var owners = _reviewOwners;
        var loginsByConnection = aggregate
            ? Connections.Where(item => item.Connected)
                .GroupBy(item => (item.Connection.Id, item.Connection.AccountId))
                .ToDictionary(group => group.Key, group => group.First().Connection.LastKnownLogin)
            : null;

        if (page is not null)
        {
            var observation = SelectedProject?.Reviews;
            var filterManaged = string.IsNullOrWhiteSpace(query) ? null : managed;
            var hasStatusFilter = ReviewFilter.HasFilter;
            if (!hasStatusFilter
                && ReferenceEquals(page.ReviewFilterObservation, observation)
                && ReferenceEquals(page.ReviewFilterManaged, filterManaged)
                && page.ReviewFilterQuery == query && page.ReviewFilterLogin == login
                && !page.ReviewFilterWork.IsFaulted && !page.ReviewFilterWork.IsCanceled)
            {
                return;
            }

            page.ReviewFilterObservation = hasStatusFilter ? null : observation;
            page.ReviewFilterManaged = filterManaged;
            page.ReviewFilterQuery = query;
            page.ReviewFilterLogin = login;
        }

        var generation = page is null ? ++_reviewFilterGeneration : ++page.ReviewFilterVersion;

        string? OwnerLogin(ObservedReview review)
        {
            if (loginsByConnection is null
                || !owners.TryGetValue(ProjectRows.ReviewIdentity(review), out var owner)
                || owner.Registration.ConnectionAccountId is not { } accountId)
            {
                return null;
            }

            return loginsByConnection.GetValueOrDefault((owner.Registration.ConnectionId, accountId));
        }

        (int OpenCount, IReadOnlyList<ObservedReview> Reviews) Compute()
        {
            var open = aggregate
                ? sources!.SelectMany(source => source).DistinctBy(ProjectRows.ReviewIdentity)
                    .Where(review => review.PullRequest.IsOpen).ToArray()
                : singleSource!.Where(review => review.PullRequest.IsOpen).ToArray();
            var rows = ReviewQuery.Search.Apply(open, managed, query, login,
                aggregate ? review => owners.GetValueOrDefault(ProjectRows.ReviewIdentity(review))?.Path : null,
                aggregate ? OwnerLogin : null);
            rows = ApplyReviewStatusFilter(rows);
            return (open.Length, rows);
        }

        void Publish((int OpenCount, IReadOnlyList<ObservedReview> Reviews) result)
        {
            if (page is not null)
            {
                page.OpenReviewCount = result.OpenCount;
                if (!ReferenceEquals(page, _activeProjectPage))
                {
                    page.StoreInactiveReviewRows(result.Reviews);
                    return;
                }
            }

            OpenReviewCount = result.OpenCount;
            ApplyFilteredReviews(result.OpenCount, result.Reviews);
        }

        var totalCount = aggregate ? sources!.Sum(source => source.Count) : singleSource!.Count;
        if (totalCount >= 128)
        {
            if (page is null)
            {
                AggregateReviewFilterWork = ProjectPageViewModel.ProjectLatestAsync(AggregateReviewFilterWork,
                    () => generation == _reviewFilterGeneration,
                    Compute, Publish, _windowCancellation);
            }
            else
            {
                page.ReviewFilterWork = ProjectPageViewModel.ProjectLatestAsync(page.ReviewFilterWork,
                    () => generation == page.ReviewFilterVersion,
                    Compute, Publish, _windowCancellation);
            }
        }
        else
        {
            Publish(Compute());
        }
    }

    private void ApplyFilteredReviews(int openCount, IReadOnlyList<ObservedReview> reviews)
    {
        var selectedIdentity = SelectedObservedReview is { } selected
            ? ProjectRows.ReviewIdentity(selected) : ((Uri Url, long NativeId)?)null;
        ProjectPageViewModel.ReconcileReviewRows(VisibleObservedReviews, reviews);
        ReconcileSelection(ProjectTabIndex.REVIEWS);
        SelectedObservedReview = VisibleObservedReviews.FirstOrDefault(item => ProjectRows.ReviewIdentity(item) == selectedIdentity);
        RefreshReviewStatusSummary();
        if (SelectedProject is not { } project)
        {
            if (IsAggregateScope)
            {
                ReviewStatus = (IsCatalogLoading, openCount, reviews.Count) switch
                {
                    (true, _, _) => Localization.Reviews.SyncPending,
                    (_, 0, _) => Localization.Reviews.NoOpenReviews,
                    (_, _, 0) => Localization.Reviews.NoMatchingReviews,
                    _ => "",
                };
            }

            return;
        }

        UpdateReviewStatus(project);
    }

    private void UpdateReviewStatus(ProjectObservation project)
    {
        var observation = project.Reviews;
        if (observation is null)
        {
            if (project.Issues.State == IssueSyncState.Pending && VisibleObservedReviews.Count == 0)
            {
                ReviewStatus = Localization.Reviews.SyncPending;
            }
            else
            {
                ReviewStatus = VisibleObservedReviews.Count == 0 ? Localization.Reviews.NoOpenReviews : "";
            }

            return;
        }

        ReviewStatus = observation.State switch
        {
            IssueSyncState.Stale => Localization.Reviews.SyncStale,
            IssueSyncState.Pending when VisibleObservedReviews.Count == 0 => Localization.Reviews.SyncPending,
            IssueSyncState.Fresh when observation.Reviews.Count == 0 => Localization.Reviews.NoOpenReviews,
            IssueSyncState.Fresh when VisibleObservedReviews.Count == 0 => Localization.Reviews.NoMatchingReviews,
            _ => "",
        };
    }

    [RelayCommand]
    private void CloseReviewDetail()
    {
        ResetReviewDetail();
        RecordNavigation();
    }

    private void ResetReviewDetail()
    {
        ReviewsModel.ResetDetail();
    }

    private void RefreshProjectReviewRows()
    {
        ReviewsModel.RefreshRows();
    }

    private Task LoadReviewDataAsync(bool reuse = false)
    {
        if (_managedIssueService is null || SelectedProject is not { } selected || _activeProjectPage is not { } page)
        {
            if (!_openingDirectReview)
            {
                ClearReviewData();
            }

            return Task.CompletedTask;
        }

        var previous = page.Reviews.Value;
        _ = LoadProjectReviewSummariesAsync(selected.Registration.Identity);
        return ReadProjectContentAsync(page, selected.Registration, page.Reviews, nameof(page.Reviews), async () =>
            ProjectRows.Retain(previous,
                await _managedIssueService.ReadReviewsAsync(selected.Registration.Identity, CancellationToken.None).ConfigureAwait(false),
                item => item.Id, ProjectRows.SameReview), reuse,
            reviews => ReviewsModel.ApplyLoaded(reviews));
    }

    private void ClearReviewData()
    {
        ReviewsModel.Clear();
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
        ResetTaskDetail();
        SelectedTask = null;
        SelectedPreparation = null;
        SelectedProjectTab = ProjectTabIndex.REVIEWS;
        var observed = SelectedProject?.Reviews?.Reviews.FirstOrDefault(item =>
            item.PullRequest.Url == review.NativeUrl && item.PullRequest.Id == review.NativeId);
        ReviewsModel.OpenManagedDetail(review, observed);
        RecordNavigation();
        return true;
    }
}