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

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private long _reviewReadGeneration;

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

    public IReadOnlyList<ManagedReview> VisibleReviews
    {
        get
        {
            return string.IsNullOrWhiteSpace(ReviewSearch) ? Reviews : Reviews.Where(item =>
                item.Reference.Contains(ReviewSearch, StringComparison.OrdinalIgnoreCase)
                || item.NativeNumber.ToString(CultureInfo.InvariantCulture).Contains(ReviewSearch, StringComparison.Ordinal)
                || item.NativeUrl.AbsoluteUri.Contains(ReviewSearch, StringComparison.OrdinalIgnoreCase)
                || item.CandidateRevisions.Any(revision => revision.Contains(ReviewSearch, StringComparison.OrdinalIgnoreCase))).ToArray();
        }
    }

    public bool HasVisibleReviews
    {
        get
        {
            return VisibleReviews.Count > 0;
        }
    }

    private async Task LoadReviewDataAsync()
    {
        var generation = ++_reviewReadGeneration;
        if (_managedIssueService is null || SelectedProject is not { } selected)
        {
            ClearReviewData();
            return;
        }

        var identity = selected.Registration.Identity;
        var stateId = selected.Registration.ProjectStateId;
        var root = RootDirectory;
        try
        {
            var reviews = await _managedIssueService.ReadReviewsAsync(identity, CancellationToken.None).ConfigureAwait(true);
            if (generation != _reviewReadGeneration || !SamePresentationScope(root, identity)
                || SelectedProject?.Registration.ProjectStateId != stateId)
            {
                return;
            }

            var selectedId = SelectedReview?.Id;
            Reviews = reviews;
            SelectedReview = Reviews.FirstOrDefault(review => review.Id == selectedId);
            ReviewDiagnostic = "";
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or InvalidDataException or ArgumentException
            or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            if (generation == _reviewReadGeneration && SamePresentationScope(root, identity)
                && SelectedProject?.Registration.ProjectStateId == stateId)
            {
                ReviewDiagnostic = exception.Message;
            }
        }
    }

    private void ClearReviewData()
    {
        ++_reviewReadGeneration;
        Reviews = [];
        SelectedReview = null;
        ReviewDiagnostic = "";
    }

    private async Task<bool> NavigateToReviewAsync(int id)
    {
        var registration = SelectedProject?.Registration;
        var root = RootDirectory;
        await LoadReviewDataAsync().ConfigureAwait(true);
        if (registration is null || !SamePresentationScope(root, registration.Identity)
            || SelectedProject?.Registration.ProjectStateId != registration.ProjectStateId
            || Reviews.FirstOrDefault(review => review.Id == id) is not { } review)
        {
            return false;
        }

        CloseIssueDetail();
        SelectedTask = null;
        SelectedPreparation = null;
        ReviewSearch = "";
        SelectedProjectTab = 2;
        SelectedReview = null;
        SelectedReview = review;
        return true;
    }
}