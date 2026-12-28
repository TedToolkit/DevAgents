// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.IssueList.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;

using Avalonia.Collections;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private bool _projectPresentationQueued;

    private bool _projectOptionsPending;

    private bool _projectFilterPending;

    private bool _resettingIssueScope;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIssueSearch))]
    public partial string Search { get; set; } = IssueQuery.DEFAULT_QUERY;

    private IReadOnlyDictionary<Uri, IssueBranch> _aggregateIssueBranches = new Dictionary<Uri, IssueBranch>();

    public IReadOnlyDictionary<Uri, IssueBranch> IssueBranches
    {
        get
        {
            return _activeProjectPage?.IssueBranches ?? _aggregateIssueBranches;
        }
    }

    public AvaloniaList<ObservedIssue> VisibleIssues
    {
        get
        {
            return _activeProjectPage?.Rows ?? _aggregateIssueRows;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpenIssueDetail))]
    [NotifyPropertyChangedFor(nameof(CanPrepareIssues))]
    [NotifyPropertyChangedFor(nameof(PrepareButtonTooltip))]
    public partial ObservedIssue? SelectedIssue { get; set; }

    [ObservableProperty]
    public partial string IssueStatus { get; set; } = Localization.Issues.NoProjectSelected;

    private void QueueProjectPresentation(bool updateOptions, bool filter)
    {
        _projectOptionsPending |= updateOptions;
        _projectFilterPending |= filter;
        if (_projectPresentationQueued || (!_projectOptionsPending && !_projectFilterPending))
        {
            return;
        }

        _projectPresentationQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _projectPresentationQueued = false;
            var pendingOptions = _projectOptionsPending;
            var pendingFilter = _projectFilterPending;
            _projectOptionsPending = false;
            _projectFilterPending = false;
            if (IsAggregateScope || _windowCancellation.IsCancellationRequested)
            {
                return;
            }

            if (pendingOptions)
            {
                UpdateProjectIssueOptions(SelectedProject?.Issues);
            }

            if (!pendingFilter)
            {
                return;
            }

            FilterIssues();
        }, DispatcherPriority.Background);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIssueFields))]
    public partial IReadOnlyList<IssueQueryOption> IssueQueryOptions { get; set; } = IssueQuery.Options(null);

    private void UpdateProjectIssueOptions(IssueObservation? observation)
    {
        if (_activeProjectPage is not { } page)
        {
            return;
        }

        if (ReferenceEquals(page.OptionsObservation, observation))
        {
            ApplyIssueOptions(page.Options);
            return;
        }

        var generation = ++page.OptionsVersion;
        void Publish(IReadOnlyList<IssueQueryOption> options)
        {
            page.OptionsObservation = observation;
            page.Options = options;
            if (!ReferenceEquals(_activeProjectPage, page))
            {
                return;
            }

            ApplyIssueOptions(options);
        }

        if (observation?.Issues.Count >= 128)
        {
            page.OptionsWork = ProjectLatestAsync(page.OptionsWork, () => generation == page.OptionsVersion,
                () => IssueQuery.Options(observation), Publish);
            return;
        }

        Publish(IssueQuery.Options(observation));
    }

    private void ApplyIssueOptions(IReadOnlyList<IssueQueryOption> options)
    {
        if (IssueQueryOptions.SequenceEqual(options))
        {
            return;
        }

        IssueQueryOptions = options;
        var updated = IssueQuery.Chips(Search, IssueQueryOptions).Where(chip =>
            IssueQueryChips.Any(previous => previous.Token == chip.Token)).ToArray();
        if (IssueQueryChips.SequenceEqual(updated))
        {
            return;
        }

        IssueQueryChips = updated;
    }

    public bool HasIssueFields
    {
        get
        {
            return IssueQueryOptions.Any(option => IssueQuery.IsFieldQualifier(option.Qualifier));
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIssueSearch))]
    public partial IReadOnlyList<IssueQueryChip> IssueQueryChips { get; set; } = IssueQuery.Chips(IssueQuery.DEFAULT_QUERY,
        IssueQuery.Options(null), true);

    public bool HasIssueSearch
    {
        get
        {
            return !string.IsNullOrEmpty(Search) || IssueQueryChips.Count > 0 || !string.IsNullOrEmpty(IssueQueryText);
        }
    }

    partial void OnSearchChanged(string value)
    {
        if (!_updatingIssueQuery)
        {
            SetIssueQuery(value, true);
        }

        if (!_resettingIssueScope)
        {
            if (_activeProjectPage is { } page)
            {
                page.Search = Search;
            }
            else
            {
                _aggregateIssueQueries[CurrentSettingsScope()] = Search;
            }
        }

        FilterIssues();
    }

    internal void CommitCompletedIssueQuery()
    {
        SetIssueQuery(Search, false);
    }

    internal void ClearIssueQuery()
    {
        SetIssueQuery("", true);
    }

    public void RemoveIssueQueryChip(IssueQueryChip chip)
    {
        SetIssueQuery(IssueQuery.Compose(IssueQueryChips.Where(item => item != chip), IssueQueryText), false);
    }

    private void SetIssueQuery(string query, bool commitTrailing)
    {
        _updatingIssueQuery = true;
        try
        {
            Search = IssueQuery.RemoveDuplicateFilters(IssueQuery.RemoveObsoleteTerms(query, commitTrailing), commitTrailing);
            var chips = IssueQuery.Chips(Search, IssueQueryOptions, commitTrailing);
            if (!IssueQueryChips.SequenceEqual(chips))
            {
                IssueQueryChips = chips;
            }

            IssueQueryText = IssueQuery.Draft(Search, chips);
        }
        finally
        {
            _updatingIssueQuery = false;
        }
    }

    [RelayCommand]
    private void ApplyIssueSearch()
    {
        SetIssueQuery(Search, true);
        FilterIssues();
    }

    private void FilterIssues()
    {
        if (_resettingIssueScope)
        {
            return;
        }

        var aggregate = IsAggregateScope;
        var page = aggregate ? null : _activeProjectPage;
        var sources = aggregate ? _scopeProjects.Select(project => project.Observation.Issues.Issues).ToArray()
            : new[] { SelectedProject?.Issues.Issues ?? Array.Empty<ObservedIssue>(), };
        var managed = ManagedIssues;
        var query = Search;
        var login = HeaderConnection?.Connection.LastKnownLogin;
        var owners = _issueOwners;
        var connections = Connections;

        if (page is not null)
        {
            var observation = SelectedProject?.Issues;
            var filterManaged = string.IsNullOrWhiteSpace(query) ? null : managed;
            if (ReferenceEquals(page.FilterObservation, observation) && ReferenceEquals(page.FilterManaged, filterManaged)
                && page.FilterQuery == query && page.FilterLogin == login && !page.FilterWork.IsFaulted && !page.FilterWork.IsCanceled)
            {
                return;
            }

            page.FilterObservation = observation;
            page.FilterManaged = filterManaged;
            page.FilterQuery = query;
            page.FilterLogin = login;
        }

        var generation = page is null ? ++_issueFilterGeneration : ++page.FilterVersion;

        string? OwnerLogin(ObservedIssue issue)
        {
            if (!owners.TryGetValue(IssueIdentity(issue), out var owner))
            {
                return null;
            }

            return connections.FirstOrDefault(item => item.Connected && item.Connection.Id == owner.Registration.ConnectionId
                && item.Connection.AccountId == owner.Registration.ConnectionAccountId)?.Connection.LastKnownLogin;
        }

        (int OpenCount, IssueHierarchy Hierarchy) Compute()
        {
            var open = sources.SelectMany(source => source).DistinctBy(IssueIdentity).Where(issue => issue.Issue.IsOpen).ToArray();
            var rows = IssueSearch.Apply(open, managed, query, login,
                aggregate ? issue => owners.GetValueOrDefault(IssueIdentity(issue))?.Path : null,
                aggregate ? OwnerLogin : null);
            return (open.Length, IssueHierarchy.Create(rows));
        }

        void Publish((int OpenCount, IssueHierarchy Hierarchy) result)
        {
            if (page is not null)
            {
                page.IssueBranches = result.Hierarchy.Branches;
                page.HasFilterResult = true;
                if (!ReferenceEquals(page, _activeProjectPage))
                {
                    page.StoreInactiveRows(result.Hierarchy.Rows);
                    return;
                }
            }
            else
            {
                _aggregateIssueBranches = result.Hierarchy.Branches;
            }

            OnPropertyChanged(nameof(IssueBranches));
            ApplyFilteredIssues(result.OpenCount, result.Hierarchy.Rows);
        }

        if (sources.Sum(source => source.Count) >= 128)
        {
            if (page is null)
            {
                _issueFilterWork = ProjectLatestAsync(_issueFilterWork, () => generation == _issueFilterGeneration, Compute, Publish);
            }
            else
            {
                page.FilterWork = ProjectLatestAsync(page.FilterWork, () => generation == page.FilterVersion, Compute, Publish);
            }
        }
        else
        {
            Publish(Compute());
        }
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

    private void ApplyFilteredIssues(int openCount, IReadOnlyList<ObservedIssue> issues)
    {
        var selectedIdentity = SelectedIssue is { } selected ? IssueIdentity(selected) : ((Uri Url, long NativeId)?)null;
        if (ProjectPageViewModel.ReconcileIssueRows(VisibleIssues, issues))
        {
            var selectedReferences = PreparationSelection.Select(item => (item.Issue.Url, item.Reference)).ToHashSet();
            var selection = issues.Where(item => selectedReferences.Contains((item.Issue.Url, item.Reference))).ToArray();
            if (!selection.SequenceEqual(PreparationSelection))
            {
                PreparationSelection = selection;
            }
        }

        SelectedIssue = VisibleIssues.FirstOrDefault(item => IssueIdentity(item) == selectedIdentity);
        if (SelectedProject is not { } project)
        {
            if (IsAggregateScope)
            {
                IssueStatus = (IsCatalogLoading, openCount, issues.Count) switch
                {
                    (true, _, _) => Localization.Issues.SyncPending,
                    (_, 0, _) => Localization.Issues.NoOpenIssues,
                    (_, _, 0) => Localization.Issues.NoMatchingIssues,
                    _ => "",
                };
            }

            return;
        }

        UpdateIssueStatus(project);
    }

    private static (Uri Url, long NativeId) IssueIdentity(ObservedIssue issue)
    {
        return (issue.Issue.Url, issue.Issue.Id);
    }

    private void UpdateIssueStatus(ProjectObservation project)
    {
        IssueStatus = project.Issues.Diagnostic ?? project.Issues.State switch
        {
            IssueSyncState.Stale => Localization.Issues.SyncStale,
            IssueSyncState.Pending when VisibleIssues.Count == 0 => Localization.Issues.SyncPending,
            IssueSyncState.Fresh when project.Issues.Issues.Count == 0 => Localization.Issues.NoOpenIssues,
            IssueSyncState.Fresh when VisibleIssues.Count == 0 => Localization.Issues.NoMatchingIssues,
            _ => "",
        };
    }
}