// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Reviews.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Collections;
using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private readonly AvaloniaList<ObservedReview> _aggregateReviewRows = [];

    private bool _projectReviewOptionsPending;

    private bool _projectReviewFilterPending;

    private bool _projectReviewPresentationQueued;

    private bool _resettingReviewScope;

    private bool _updatingReviewQuery;

    private bool _openingDirectReview;

    private long _reviewFilterGeneration;

    private Task _reviewFilterWork = Task.CompletedTask;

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
            if (string.Equals(ReviewsModel.ReviewSearch, value, StringComparison.Ordinal))
            {
                return;
            }

            ReviewsModel.ReviewSearch = value;
            OnReviewSearchChanged(value);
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
            ReviewSearch = ReviewQuery.Compose(ReviewQueryChips, value);
        }
        finally
        {
            _updatingReviewQuery = false;
        }
    }

    [ObservableProperty]
    public partial IReadOnlyList<IssueQueryOption> ReviewQueryOptions { get; set; } = ReviewQuery.Options(null);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReviewSearch))]
    public partial IReadOnlyList<IssueQueryChip> ReviewQueryChips { get; set; } = ReviewQuery.Chips(ReviewQuery.DEFAULT_QUERY,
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
                || ReviewStatusFilter is not null
                || ReviewArchiveFilter != TaskArchiveFilter.All;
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

    private void QueueProjectReviewPresentation(bool updateOptions, bool filter)
    {
        _projectReviewOptionsPending |= updateOptions;
        _projectReviewFilterPending |= filter;
        if (_projectReviewPresentationQueued || (!_projectReviewOptionsPending && !_projectReviewFilterPending))
        {
            return;
        }

        _projectReviewPresentationQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _projectReviewPresentationQueued = false;
            var pendingOptions = _projectReviewOptionsPending;
            var pendingFilter = _projectReviewFilterPending;
            _projectReviewOptionsPending = false;
            _projectReviewFilterPending = false;
            if (IsAggregateScope || _windowCancellation.IsCancellationRequested)
            {
                return;
            }

            if (pendingOptions)
            {
                UpdateProjectReviewOptions(SelectedProject?.Reviews);
            }

            if (!pendingFilter)
            {
                return;
            }

            FilterReviews();
        }, DispatcherPriority.Background);
    }

    private void UpdateProjectReviewOptions(ReviewObservation? observation)
    {
        if (_activeProjectPage is not { } page)
        {
            return;
        }

        if (ReferenceEquals(page.ReviewOptionsObservation, observation))
        {
            ApplyReviewOptions(page.ReviewOptions);
            return;
        }

        var generation = ++page.ReviewOptionsVersion;
        void Publish(IReadOnlyList<IssueQueryOption> options)
        {
            page.ReviewOptionsObservation = observation;
            page.ReviewOptions = options;
            if (!ReferenceEquals(_activeProjectPage, page))
            {
                return;
            }

            ApplyReviewOptions(options);
        }

        if (observation?.Reviews.Count >= 128)
        {
            page.ReviewOptionsWork = ProjectLatestAsync(page.ReviewOptionsWork, () => generation == page.ReviewOptionsVersion,
                () => ReviewQuery.Options(observation), Publish);
            return;
        }

        Publish(ReviewQuery.Options(observation));
    }

    private void ApplyReviewOptions(IReadOnlyList<IssueQueryOption> options)
    {
        if (ReviewQueryOptions.SequenceEqual(options))
        {
            return;
        }

        ReviewQueryOptions = options;
        var activeTokens = new HashSet<IssueQueryToken>(ReviewQueryChips.Select(previous => previous.Token));
        var updated = ReviewQuery.Chips(ReviewSearch, ReviewQueryOptions).Where(chip => activeTokens.Contains(chip.Token)).ToArray();
        if (ReviewQueryChips.SequenceEqual(updated))
        {
            return;
        }

        ReviewQueryChips = updated;
    }

    private void OnReviewSearchChanged(string value)
    {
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
            ReviewStatusFilter = null;
            ReviewArchiveFilter = TaskArchiveFilter.All;
        }
        finally
        {
            _resettingReviewScope = false;
        }

        SetReviewQuery("", true);
        FilterReviews();
    }

    public void RemoveReviewQueryChip(IssueQueryChip chip)
    {
        SetReviewQuery(ReviewQuery.Compose(ReviewQueryChips.Where(item => item != chip), ReviewQueryText), false);
    }

    private void SetReviewQuery(string query, bool commitTrailing)
    {
        _updatingReviewQuery = true;
        try
        {
            ReviewSearch = ReviewQuery.RemoveDuplicateFilters(
                ReviewQuery.RemoveObsoleteTerms(query, commitTrailing), commitTrailing);
            var chips = ReviewQuery.Chips(ReviewSearch, ReviewQueryOptions, commitTrailing);
            if (!ReviewQueryChips.SequenceEqual(chips))
            {
                ReviewQueryChips = chips;
            }

            ReviewQueryText = ReviewQuery.Draft(ReviewSearch, chips);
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
            var hasStatusFilter = ReviewStatusFilter is not null || ReviewArchiveFilter != TaskArchiveFilter.All;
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
                || !owners.TryGetValue(ReviewIdentity(review), out var owner)
                || owner.Registration.ConnectionAccountId is not { } accountId)
            {
                return null;
            }

            return loginsByConnection.GetValueOrDefault((owner.Registration.ConnectionId, accountId));
        }

        (int OpenCount, IReadOnlyList<ObservedReview> Reviews) Compute()
        {
            var open = aggregate
                ? sources!.SelectMany(source => source).DistinctBy(ReviewIdentity).Where(review => review.PullRequest.IsOpen).ToArray()
                : singleSource!.Where(review => review.PullRequest.IsOpen).ToArray();
            var rows = Services.ReviewSearch.Apply(open, managed, query, login,
                aggregate ? review => owners.GetValueOrDefault(ReviewIdentity(review))?.Path : null,
                aggregate ? OwnerLogin : null);
            rows = ApplyReviewStatusFilter(rows);
            return (open.Length, rows);
        }

        void Publish((int OpenCount, IReadOnlyList<ObservedReview> Reviews) result)
        {
            if (page is not null)
            {
                page.HasReviewFilterResult = true;
                if (!ReferenceEquals(page, _activeProjectPage))
                {
                    page.StoreInactiveReviewRows(result.Reviews);
                    return;
                }
            }

            ApplyFilteredReviews(result.OpenCount, result.Reviews);
        }

        var totalCount = aggregate ? sources!.Sum(source => source.Count) : singleSource!.Count;
        if (totalCount >= 128)
        {
            if (page is null)
            {
                _reviewFilterWork = ProjectLatestAsync(_reviewFilterWork, () => generation == _reviewFilterGeneration, Compute, Publish);
            }
            else
            {
                page.ReviewFilterWork = ProjectLatestAsync(page.ReviewFilterWork, () => generation == page.ReviewFilterVersion,
                    Compute, Publish);
            }
        }
        else
        {
            Publish(Compute());
        }
    }

    private void ApplyFilteredReviews(int openCount, IReadOnlyList<ObservedReview> reviews)
    {
        var selectedIdentity = SelectedObservedReview is { } selected ? ReviewIdentity(selected) : ((Uri Url, long NativeId)?)null;
        ProjectPageViewModel.ReconcileReviewRows(VisibleObservedReviews, reviews);
        SelectedObservedReview = VisibleObservedReviews.FirstOrDefault(item => ReviewIdentity(item) == selectedIdentity);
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

    private static (Uri Url, long NativeId) ReviewIdentity(ObservedReview review)
    {
        return (review.PullRequest.Url, review.PullRequest.Id);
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

        ReviewStatus = observation.Diagnostic ?? observation.State switch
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