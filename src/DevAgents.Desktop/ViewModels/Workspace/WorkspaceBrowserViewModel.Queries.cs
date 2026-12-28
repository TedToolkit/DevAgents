// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Queries.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Threading;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private readonly PendingQueryRefresh _issueRefresh = new();

    private readonly PendingQueryRefresh _reviewRefresh = new();

    private void QueueProjectIssuePresentation(bool updateOptions, bool filter)
    {
        QueueProjectPresentation(_issueRefresh, updateOptions, filter, page =>
        {
            var observation = SelectedProject?.Issues;
            UpdateProjectOptions(page, page.IssueOptions, observation, observation?.Issues.Count ?? 0, ApplyIssueOptions);
        }, FilterIssues);
    }

    private void QueueProjectReviewPresentation(bool updateOptions, bool filter)
    {
        QueueProjectPresentation(_reviewRefresh, updateOptions, filter, page =>
        {
            var observation = SelectedProject?.Reviews;
            UpdateProjectOptions(page, page.ReviewOptions, observation, observation?.Reviews.Count ?? 0, ApplyReviewOptions);
        }, FilterReviews);
    }

    private void QueueProjectPresentation(PendingQueryRefresh pending, bool updateOptions, bool filter,
        Action<ProjectPageViewModel> refreshOptions, Action filterRows)
    {
        var queued = pending.Options || pending.Filter;
        pending.Options |= updateOptions;
        pending.Filter |= filter;
        if (queued || (!updateOptions && !filter))
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            var optionsRequested = pending.Options;
            var filterRequested = pending.Filter;
            pending.Options = false;
            pending.Filter = false;
            if (IsAggregateScope || _windowCancellation.IsCancellationRequested)
            {
                return;
            }

            if (optionsRequested && _activeProjectPage is { } page)
            {
                refreshOptions(page);
            }

            if (!filterRequested)
            {
                return;
            }

            filterRows();
        }, DispatcherPriority.Background);
    }

    private void UpdateProjectOptions<T>(ProjectPageViewModel page, ProjectPageViewModel.QueryOptionCache<T> cache,
        T? observation, int count, Action<IReadOnlyList<QueryOption>> apply)
        where T : class
    {
        if (ReferenceEquals(cache.Observation, observation))
        {
            apply(cache.Value);
            return;
        }

        var generation = ++cache.Version;
        void Publish(IReadOnlyList<QueryOption> options)
        {
            cache.Observation = observation;
            cache.Value = options;
            if (!ReferenceEquals(_activeProjectPage, page))
            {
                return;
            }

            apply(options);
        }

        if (count >= 128)
        {
            cache.Work = ProjectLatestAsync(cache.Work, () => generation == cache.Version,
                () => cache.Build(observation), Publish);
            return;
        }

        Publish(cache.Build(observation));
    }

    private async Task ProjectLatestAsync<T>(Task previous, Func<bool> isCurrent, Func<T> compute, Action<T> apply)
    {
        await previous.ConfigureAwait(true);
        if (!isCurrent() || _windowCancellation.IsCancellationRequested)
        {
            return;
        }

        var result = await Task.Run(compute).ConfigureAwait(true);
        if (!isCurrent() || _windowCancellation.IsCancellationRequested)
        {
            return;
        }

        apply(result);
    }

    private sealed class PendingQueryRefresh
    {
        public bool Options { get; set; }

        public bool Filter { get; set; }
    }
}