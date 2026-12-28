// -----------------------------------------------------------------------
// <copyright file="ProjectPageViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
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

    public AvaloniaList<ObservedReview> ReviewRows { get; } = [];

    public ObservableCollection<TaskOverview> VisibleTasks { get; } = [];

    public ObservableCollection<TaskPreparationItem> VisiblePreparations { get; } = [];

    public ObservableCollection<ManagedReview> VisibleReviews { get; } = [];

    public DiagnosticState Diagnostics { get; } = new();

    public long AuthorityVersion { get; private set; }

    public string Search { get; set; } = IssueQuery.DEFAULT_QUERY;

    public string ReviewSearch { get; set; } = ReviewQuery.DEFAULT_QUERY;

    public ReviewObservation? ReviewOptionsObservation { get; set; }

    public IReadOnlyList<IssueQueryOption> ReviewOptions { get; set; } = ReviewQuery.Options(null);

    public long ReviewOptionsVersion { get; set; }

    public Task ReviewOptionsWork { get; set; } = Task.CompletedTask;

    public long ReviewFilterVersion { get; set; }

    public Task ReviewFilterWork { get; set; } = Task.CompletedTask;

    public ReviewObservation? ReviewFilterObservation { get; set; }

    public IReadOnlyList<ManagedReview>? ReviewFilterManaged { get; set; }

    public string? ReviewFilterQuery { get; set; }

    public string? ReviewFilterLogin { get; set; }

    public bool HasReviewFilterResult { get; set; }

    public IssueObservation? OptionsObservation { get; set; }

    public IReadOnlyList<IssueQueryOption> Options { get; set; } = IssueQuery.Options(null);

    public long OptionsVersion { get; set; }

    public Task OptionsWork { get; set; } = Task.CompletedTask;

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
        if (reviews.Count == 0)
        {
            if (rows.Count == 0)
            {
                return false;
            }

            rows.Clear();
            return true;
        }

        var wanted = reviews.Select(ReviewIdentity).ToHashSet();
        var changed = false;
        var removedCount = 0;
        for (var index = rows.Count - 1; index >= 0; index--)
        {
            if (!wanted.Contains(ReviewIdentity(rows[index])))
            {
                removedCount++;
            }
        }

        if (rows.Count == 0 || removedCount > rows.Count / 2)
        {
            rows.Clear();
            rows.AddRange(reviews);
            return true;
        }

        for (var index = rows.Count - 1; index >= 0; index--)
        {
            if (!wanted.Contains(ReviewIdentity(rows[index])))
            {
                rows.RemoveAt(index);
                changed = true;
            }
        }

        var indexByIdentity = new Dictionary<(Uri Url, long NativeId), int>(rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            indexByIdentity[ReviewIdentity(rows[i])] = i;
        }

        for (var index = 0; index < reviews.Count; index++)
        {
            if (index >= rows.Count)
            {
                rows.AddRange(reviews.Skip(index));
                return true;
            }

            var review = reviews[index];
            var targetId = ReviewIdentity(review);
            if (ReviewIdentity(rows[index]) != targetId)
            {
                if (indexByIdentity.TryGetValue(targetId, out var existingIndex) && existingIndex > index)
                {
                    rows.Move(existingIndex, index);
                    for (var k = index; k <= existingIndex; k++)
                    {
                        indexByIdentity[ReviewIdentity(rows[k])] = k;
                    }
                }
                else
                {
                    rows.Insert(index, review);
                    for (var k = index; k < rows.Count; k++)
                    {
                        indexByIdentity[ReviewIdentity(rows[k])] = k;
                    }
                }

                changed = true;
            }

            var previous = rows[index];
            if (previous.Revision == review.Revision
                && previous.PullRequest.Author == review.PullRequest.Author
                && previous.PullRequest.CreatedAt == review.PullRequest.CreatedAt
                && previous.PullRequest.Url == review.PullRequest.Url
                && previous.PullRequest.Reviewers.SequenceEqual(review.PullRequest.Reviewers)
                && previous.PullRequest.Assignees.SequenceEqual(review.PullRequest.Assignees))
            {
                continue;
            }

            rows[index] = review;
            changed = true;
        }

        return changed;
    }

    private static (Uri Url, long NativeId) ReviewIdentity(ObservedReview review)
    {
        return (review.PullRequest.Url, review.PullRequest.Id);
    }

    internal static bool ReconcileIssueRows(AvaloniaList<ObservedIssue> rows, IReadOnlyList<ObservedIssue> issues)
    {
        if (issues.Count == 0)
        {
            if (rows.Count == 0)
            {
                return false;
            }

            rows.Clear();
            return true;
        }

        var wanted = issues.Select(Identity).ToHashSet();
        var changed = false;
        var removedCount = 0;
        for (var index = rows.Count - 1; index >= 0; index--)
        {
            if (!wanted.Contains(Identity(rows[index])))
            {
                removedCount++;
            }
        }

        if (rows.Count == 0 || removedCount > rows.Count / 2)
        {
            rows.Clear();
            rows.AddRange(issues);
            return true;
        }

        for (var index = rows.Count - 1; index >= 0; index--)
        {
            if (!wanted.Contains(Identity(rows[index])))
            {
                rows.RemoveAt(index);
                changed = true;
            }
        }

        var indexByIdentity = new Dictionary<(Uri Url, long NativeId), int>(rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            indexByIdentity[Identity(rows[i])] = i;
        }

        for (var index = 0; index < issues.Count; index++)
        {
            if (index >= rows.Count)
            {
                rows.AddRange(issues.Skip(index));
                return true;
            }

            var issue = issues[index];
            var targetId = Identity(issue);
            if (Identity(rows[index]) != targetId)
            {
                if (indexByIdentity.TryGetValue(targetId, out var existingIndex) && existingIndex > index)
                {
                    rows.Move(existingIndex, index);
                    for (var k = index; k <= existingIndex; k++)
                    {
                        indexByIdentity[Identity(rows[k])] = k;
                    }
                }
                else
                {
                    rows.Insert(index, issue);
                    for (var k = index; k < rows.Count; k++)
                    {
                        indexByIdentity[Identity(rows[k])] = k;
                    }
                }

                changed = true;
            }

            var previous = rows[index];
            if (previous.Reference == issue.Reference && previous.IsCandidate == issue.IsCandidate
                && previous.Issue.Author == issue.Issue.Author && previous.Issue.IssueType == issue.Issue.IssueType
                && previous.Issue.IssueTypeColor == issue.Issue.IssueTypeColor
                && (previous.Issue.Fields ?? []).SequenceEqual(issue.Issue.Fields ?? [])
                && previous.Issue.CreatedAt == issue.Issue.CreatedAt
                && previous.Issue.Url == issue.Issue.Url && previous.Issue.Assignees.SequenceEqual(issue.Issue.Assignees))
            {
                continue;
            }

            rows[index] = issue;
            changed = true;
        }

        return changed;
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
        OptionsVersion++;
        Rows.Clear();
        OptionsObservation = null;
        Options = IssueQuery.Options(null);
        FilterObservation = null;
        FilterManaged = null;
        FilterQuery = null;
        FilterLogin = null;
        HasFilterResult = false;
        FilterWork = Task.CompletedTask;
        OptionsWork = Task.CompletedTask;
        ReviewFilterVersion++;
        ReviewOptionsVersion++;
        ReviewRows.Clear();
        ReviewOptionsObservation = null;
        ReviewOptions = ReviewQuery.Options(null);
        ReviewFilterObservation = null;
        ReviewFilterManaged = null;
        ReviewFilterQuery = null;
        ReviewFilterLogin = null;
        HasReviewFilterResult = false;
        ReviewFilterWork = Task.CompletedTask;
        ReviewOptionsWork = Task.CompletedTask;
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

    public sealed record TaskData(IReadOnlyList<TaskOverview> Tasks, IReadOnlyList<TaskPreparationItem> Requests,
        Dictionary<TaskIssueSelection, ObservedIssue> IssueSnapshots, Dictionary<TaskIssueSelection, RequirementInventory> Inventories);

    /// <summary>Reuses a checkout's in-flight read and retains its last completed value.</summary>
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
            T result;
            try
            {
                result = await Task.Run(read).ConfigureAwait(true);
            }
            catch (Exception exception) when (version != _version && exception is IOException or InvalidDataException
                or InvalidOperationException or ArgumentException or UnauthorizedAccessException or JsonException
                or OperationCanceledException)
            {
                return null;
            }

            if (version != _version)
            {
                return null;
            }

            Value = result;
            SuccessfulVersion = version;
            return result;
        }
    }
}