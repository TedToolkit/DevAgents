// -----------------------------------------------------------------------
// <copyright file="ProjectPageViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Collections;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

/// <summary>Owns the presentation and independent content reads of one registered checkout.</summary>
internal sealed class ProjectPageViewModel
{
    public AvaloniaList<ObservedIssue> Rows { get; } = [];

    public DiagnosticState Diagnostics { get; } = new();

    public long AuthorityVersion { get; private set; }

    public string RowQuery { get; set; } = "";

    public IReadOnlyList<ObservedIssue> UnfilteredRows { get; set; } = [];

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

    public void Activate()
    {
        if (RowQuery.Length == 0)
        {
            return;
        }

        StoreInactiveRows(UnfilteredRows, "");
        FilterVersion++;
    }

    public void StoreInactiveRows(IReadOnlyList<ObservedIssue> rows, string query)
    {
        if (!Rows.SequenceEqual(rows))
        {
            Rows.Clear();
            Rows.AddRange(rows);
        }

        RowQuery = query;
    }

    public void InvalidateAuthority()
    {
        AuthorityVersion++;
        Diagnostics.Clear();
        FilterVersion++;
        OptionsVersion++;
        Rows.Clear();
        RowQuery = "";
        UnfilteredRows = [];
        OptionsObservation = null;
        Options = IssueQuery.Options(null);
        FilterObservation = null;
        FilterManaged = null;
        FilterQuery = null;
        FilterLogin = null;
        HasFilterResult = false;
        FilterWork = Task.CompletedTask;
        OptionsWork = Task.CompletedTask;
        RefreshWork = Task.CompletedTask;
        IsRefreshing = false;
        ContentObservationTime = null;
        Tasks.Invalidate();
        ManagedIssues.Invalidate();
        Reviews.Invalidate();
    }

    public sealed record TaskData(IReadOnlyList<TaskOverview> Tasks, IReadOnlyList<TaskPreparationItem> Requests,
        Dictionary<TaskIssueSelection, ObservedIssue> IssueSnapshots, Dictionary<TaskIssueSelection, RequirementInventory> Inventories);

    /// <summary>Reuses a checkout's in-flight read and retains its last completed value.</summary>
    public sealed class ReadSlot<T>
        where T : class
    {
        private Task<T?>? _flight;

        private long _version;

        public T? Value { get; private set; }

        public void Invalidate()
        {
            _version++;
            _flight = null;
            Value = null;
        }

        public Task<T?> ReadAsync(Func<Task<T>> read, bool reuse)
        {
            if (reuse && _flight is { IsCompleted: false, } pending)
            {
                return pending;
            }

            if (reuse && Value is not null)
            {
                return Task.FromResult<T?>(Value);
            }

            var version = ++_version;
            _flight = LoadAsync(read, version);
            return _flight;
        }

        private async Task<T?> LoadAsync(Func<Task<T>> read, long version)
        {
            var result = await Task.Run(read).ConfigureAwait(true);
            if (version != _version)
            {
                return null;
            }

            Value = result;
            return result;
        }
    }
}