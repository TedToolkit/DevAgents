// -----------------------------------------------------------------------
// <copyright file="ProjectPageViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Runtime.ExceptionServices;
using System.Text.Json;

using Avalonia.Collections;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

/// <summary>Owns the presentation and independent content reads of one registered checkout.</summary>
internal sealed class ProjectPageViewModel
{
    public AvaloniaList<ObservedIssue> Rows { get; } = [];

    public IReadOnlyDictionary<Uri, IssueBranch> IssueBranches { get; set; } = new Dictionary<Uri, IssueBranch>();

    public AvaloniaList<ObservedReview> ReviewRows { get; } = [];

    public ObservableCollection<TaskOverview> VisibleTasks { get; } = [];

    public ObservableCollection<TaskPreparationItem> VisiblePreparations { get; } = [];

    public ObservableCollection<ManagedReview> VisibleReviews { get; } = [];

    public DiagnosticState Diagnostics { get; } = new();

    public long AuthorityVersion { get; private set; }

    public string Search { get; set; } = IssueQuery.DEFAULT_QUERY;

    public string ReviewSearch { get; set; } = ReviewQuery.DEFAULT_QUERY;

    public QueryOptionCache<ReviewObservation> ReviewOptions { get; } = new(ReviewQuery.Options);

    public long ReviewFilterVersion { get; set; }

    public Task ReviewFilterWork { get; set; } = Task.CompletedTask;

    public ReviewObservation? ReviewFilterObservation { get; set; }

    public IReadOnlyList<ManagedReview>? ReviewFilterManaged { get; set; }

    public string? ReviewFilterQuery { get; set; }

    public string? ReviewFilterLogin { get; set; }

    public bool HasReviewFilterResult { get; set; }

    public QueryOptionCache<IssueObservation> IssueOptions { get; } = new(IssueQuery.Options);

    public long FilterVersion { get; set; }

    public Task FilterWork { get; set; } = Task.CompletedTask;

    public IssueObservation? FilterObservation { get; set; }

    public IReadOnlyList<ManagedIssue>? FilterManaged { get; set; }

    public string? FilterQuery { get; set; }

    public string? FilterLogin { get; set; }

    public bool HasFilterResult { get; set; }

    public Task RefreshWork { get; set; } = Task.CompletedTask;

    public bool IsRefreshing { get; set; }

    public DateTimeOffset? ContentObservationTime { get; set; }

    public ReadSlot<TaskData> Tasks { get; } = new();

    public ReadSlot<IReadOnlyList<ManagedIssue>> ManagedIssues { get; } = new();

    public ReadSlot<IReadOnlyList<ManagedReview>> Reviews { get; } = new();

    public void StoreInactiveRows(IReadOnlyList<ObservedIssue> rows)
    {
        ReconcileIssueRows(Rows, rows);
    }

    public void StoreInactiveReviewRows(IReadOnlyList<ObservedReview> rows)
    {
        ReconcileReviewRows(ReviewRows, rows);
    }

    internal static bool ReconcileReviewRows(AvaloniaList<ObservedReview> rows, IReadOnlyList<ObservedReview> reviews)
    {
        return ReconcileRows(rows, reviews, ReviewIdentity, static (previous, review) =>
            previous.Revision == review.Revision
            && previous.PullRequest.Author == review.PullRequest.Author
            && previous.PullRequest.CreatedAt == review.PullRequest.CreatedAt
            && previous.PullRequest.Url == review.PullRequest.Url
            && previous.PullRequest.Reviewers.SequenceEqual(review.PullRequest.Reviewers)
            && previous.PullRequest.Assignees.SequenceEqual(review.PullRequest.Assignees));
    }

    internal static bool ReconcileIssueRows(AvaloniaList<ObservedIssue> rows, IReadOnlyList<ObservedIssue> issues)
    {
        return ReconcileRows(rows, issues, Identity, static (previous, issue) =>
            previous.Reference == issue.Reference && previous.IsCandidate == issue.IsCandidate
            && previous.Issue.Author == issue.Issue.Author && previous.Issue.IssueType == issue.Issue.IssueType
            && previous.Issue.IssueTypeColor == issue.Issue.IssueTypeColor
            && (previous.Issue.Fields ?? []).SequenceEqual(issue.Issue.Fields ?? [])
            && (previous.Issue.Relationships?.Matches(issue.Issue.Relationships) ?? issue.Issue.Relationships is null)
            && previous.Issue.CreatedAt == issue.Issue.CreatedAt
            && previous.Issue.Url == issue.Issue.Url && previous.Issue.Assignees.SequenceEqual(issue.Issue.Assignees));
    }

    private static bool ReconcileRows<T, TKey>(
        AvaloniaList<T> rows,
        IReadOnlyList<T> items,
        Func<T, TKey> keySelector,
        Func<T, T, bool> isUnchanged)
        where TKey : notnull
    {
        if (items.Count == 0)
        {
            if (rows.Count == 0)
            {
                return false;
            }

            rows.Clear();
            return true;
        }

        var wanted = items.Select(keySelector).ToHashSet();
        var changed = false;
        var removedCount = 0;
        for (var index = rows.Count - 1; index >= 0; index--)
        {
            if (!wanted.Contains(keySelector(rows[index])))
            {
                removedCount++;
            }
        }

        if (rows.Count == 0 || removedCount > rows.Count / 2)
        {
            rows.Clear();
            rows.AddRange(items);
            return true;
        }

        for (var index = rows.Count - 1; index >= 0; index--)
        {
            if (!wanted.Contains(keySelector(rows[index])))
            {
                rows.RemoveAt(index);
                changed = true;
            }
        }

        var indexByIdentity = new Dictionary<TKey, int>(rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            indexByIdentity[keySelector(rows[i])] = i;
        }

        for (var index = 0; index < items.Count; index++)
        {
            if (index >= rows.Count)
            {
                rows.AddRange(items.Skip(index));
                return true;
            }

            var item = items[index];
            var targetId = keySelector(item);
            if (!EqualityComparer<TKey>.Default.Equals(keySelector(rows[index]), targetId))
            {
                if (indexByIdentity.TryGetValue(targetId, out var existingIndex) && existingIndex > index)
                {
                    rows.Move(existingIndex, index);
                    for (var k = index; k <= existingIndex; k++)
                    {
                        indexByIdentity[keySelector(rows[k])] = k;
                    }
                }
                else
                {
                    rows.Insert(index, item);
                    for (var k = index; k < rows.Count; k++)
                    {
                        indexByIdentity[keySelector(rows[k])] = k;
                    }
                }

                changed = true;
            }

            if (isUnchanged(rows[index], item))
            {
                continue;
            }

            rows[index] = item;
            changed = true;
        }

        return changed;
    }

    private static (Uri Url, long NativeId) ReviewIdentity(ObservedReview review)
    {
        return (review.PullRequest.Url, review.PullRequest.Id);
    }

    private static (Uri Url, long NativeId) Identity(ObservedIssue issue)
    {
        return (issue.Issue.Url, issue.Issue.Id);
    }

    public void InvalidateAuthority()
    {
        AuthorityVersion++;
        Diagnostics.Clear();
        FilterVersion++;
        IssueOptions.Invalidate();
        Rows.Clear();
        FilterObservation = null;
        FilterManaged = null;
        FilterQuery = null;
        FilterLogin = null;
        HasFilterResult = false;
        FilterWork = Task.CompletedTask;
        ReviewFilterVersion++;
        ReviewOptions.Invalidate();
        ReviewRows.Clear();
        ReviewFilterObservation = null;
        ReviewFilterManaged = null;
        ReviewFilterQuery = null;
        ReviewFilterLogin = null;
        HasReviewFilterResult = false;
        ReviewFilterWork = Task.CompletedTask;
        RefreshWork = Task.CompletedTask;
        IsRefreshing = false;
        ContentObservationTime = null;
        Tasks.Invalidate();
        ManagedIssues.Invalidate();
        Reviews.Invalidate();
        VisibleTasks.Clear();
        VisiblePreparations.Clear();
        VisibleReviews.Clear();
    }

    public static async Task ProjectLatestAsync<T>(Task previous, Func<bool> isCurrent, Func<T> compute, Action<T> apply,
        CancellationToken cancellationToken)
    {
        await previous.ConfigureAwait(true);
        if (!isCurrent() || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var result = await Task.Run(compute).ConfigureAwait(true);
        if (!isCurrent() || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        apply(result);
    }

    public sealed class QueryOptionCache<T>(Func<T?, IReadOnlyList<QueryOption>> build)
        where T : class
    {
        private T? _observation;

        private long _version;

        public IReadOnlyList<QueryOption> Value { get; private set; } = build(null);

        public Task Work { get; private set; } = Task.CompletedTask;

        public void Update(T? observation, int count, Action<IReadOnlyList<QueryOption>> apply,
            in CancellationToken cancellationToken)
        {
            // Returning to a cached observation also supersedes any in-flight projection.
            var generation = ++_version;
            if (ReferenceEquals(_observation, observation))
            {
                apply(Value);
                return;
            }

            void Publish(IReadOnlyList<QueryOption> options)
            {
                _observation = observation;
                Value = options;
                apply(options);
            }

            if (count >= 128)
            {
                Work = ProjectLatestAsync(Work, () => generation == _version, () => build(observation), Publish, cancellationToken);
                return;
            }

            Publish(build(observation));
        }

        public void Invalidate()
        {
            _version++;
            _observation = null;
            Value = build(null);
            Work = Task.CompletedTask;
        }
    }

    public sealed record TaskData(IReadOnlyList<TaskOverview> Tasks, IReadOnlyList<TaskPreparationItem> Requests,
        Dictionary<TaskIssueSelection, ObservedIssue> IssueSnapshots, Dictionary<TaskIssueSelection, RequirementInventory> Inventories);

    /// <summary>Reuses a checkout's in-flight read and retains its last completed value.</summary>
    /// <typeparam name="T"></typeparam>
    public sealed class ReadSlot<T>
        where T : class
    {
        private Task<T?>? _flight;

        private long _version;

        public long Version
        {
            get
            {
                return _version;
            }
        }

        public T? Value { get; private set; }

        public long SuccessfulVersion { get; private set; }

        public bool IsReading
        {
            get
            {
                return _flight is { IsCompleted: false, };
            }
        }

        public void Invalidate()
        {
            _version++;
            _flight = null;
            Value = null;
        }

        public void MarkStale()
        {
            _version++;
            _flight = null;
        }

        public Task<T?> ReadAsync(Func<Task<T>> read, bool reuse)
        {
            if (reuse && _flight is { IsCompleted: false, } pending)
            {
                return pending;
            }

            if (reuse && Value is not null && SuccessfulVersion == _version)
            {
                return Task.FromResult<T?>(Value);
            }

            var version = ++_version;
            _flight = LoadAsync(read, version);
            return _flight;
        }

        private async Task<T?> LoadAsync(Func<Task<T>> read, long version)
        {
            // Observe checkout failures on the worker even if the window closes before the UI callback runs.
            var (result, failure) = await Task.Run(() => ReadOnWorkerAsync(read)).ConfigureAwait(true);

            if (version != _version)
            {
                return null;
            }

            if (failure is not null)
            {
                ExceptionDispatchInfo.Throw(failure);
            }

            Value = result;
            SuccessfulVersion = version;
            return result;
        }

        private static async Task<(T? Value, Exception? Failure)> ReadOnWorkerAsync(Func<Task<T>> read)
        {
            try
            {
                return (await read().ConfigureAwait(false), null);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException
                or ArgumentException or UnauthorizedAccessException or JsonException or OperationCanceledException)
            {
                return (null, exception);
            }
        }
    }
}