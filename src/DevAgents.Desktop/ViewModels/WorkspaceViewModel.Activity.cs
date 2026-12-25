// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.Activity.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Collections;
using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    private static readonly TimeSpan _activityTickerDwell = TimeSpan.FromSeconds(3);

    private readonly HashSet<(Guid ProjectStateId, RepositoryIdentity Identity)> _reconciledRestartProjects = [];

    private readonly List<AgentActivityMessage> _pendingTickerQueue = [];

    private IReadOnlyList<AgentActivityMessage> _allActivityMessages = [];

    private DispatcherTimer? _activityTickerTimer;

    private DispatcherTimer? _activityClockTimer;

    private DateTimeOffset _lastTickerSwitchAt = DateTimeOffset.MinValue;

    private Guid? _lastBroadcastTickerId;

    private bool _isActivityTickerHovered;

    private bool _isActivityPopupOpen;

    private bool _activityPopupLoadedAll;

    private long _activityPopupLoadVersion;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActivityTicker))]
    [NotifyPropertyChangedFor(nameof(ActivityTickerText))]
    [NotifyPropertyChangedFor(nameof(ActivityStatusTooltip))]
    public partial AgentActivityItem? CurrentActivityTicker { get; set; }

    [ObservableProperty]
    public partial int ActionRequiredActivityCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActivitySearchQuery))]
    public partial string ActivitySearchQuery { get; set; } = "";

    [ObservableProperty]
    public partial bool HasFilteredActivityMessages { get; set; }

    [ObservableProperty]
    public partial bool HasAnyActivityMessages { get; set; }

    public AvaloniaList<AgentActivityItem> FilteredActivityMessages { get; } = [];

    public AvaloniaList<AgentActivityItem> VisibleActivityMessages { get; } = [];

    public bool HasActivityTicker
    {
        get
        {
            return CurrentActivityTicker is not null;
        }
    }

    public string ActivityTickerText
    {
        get
        {
            return CurrentActivityTicker?.TickerText ?? Localization.Activity.EmptyTicker;
        }
    }

    public bool HasActivitySearchQuery
    {
        get
        {
            return !string.IsNullOrWhiteSpace(ActivitySearchQuery);
        }
    }

    public string ActivityStatusTooltip
    {
        get
        {
            return CurrentActivityTicker?.TooltipText ?? Localization.Activity.TooltipIdle;
        }
    }

    internal void SetActivityTickerHovered(bool hovered)
    {
        _isActivityTickerHovered = hovered;
        if (hovered)
        {
            return;
        }

        TryAdvanceActivityTicker();
    }

    internal void OpenActivityPopup()
    {
        _isActivityPopupOpen = true;
        _activityPopupLoadedAll = false;
        var version = ++_activityPopupLoadVersion;
        VisibleActivityMessages.Clear();
        ScheduleActivityPopupBatch(version, 0);
    }

    internal void CloseActivityPopup()
    {
        _isActivityPopupOpen = false;
        _activityPopupLoadedAll = false;
        _activityPopupLoadVersion++;
        VisibleActivityMessages.Clear();
    }

    private void InitializeActivityFeed()
    {
        if (_activity is not null)
        {
            _activity.Changed += ActivityServiceChanged;
            ApplyActivityState(_activity.State);
        }

        _activityClockTimer = new() { Interval = TimeSpan.FromSeconds(5), };
        _activityClockTimer.Tick += OnActivityClockTimerTick;
        _activityClockTimer.Start();

        Browser.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is not (nameof(Browser.RootDirectory) or nameof(Browser.IsOpen)) || !Browser.IsOpen)
            {
                return;
            }

            _ = ReconcileOpenWorkspaceAfterRestartAsync();
        };

        PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(PendingDecisions))
            {
                return;
            }

            _ = ReconcilePendingDecisionsActivityAsync();
        };
    }

    private void DetachActivityFeed()
    {
        if (_activity is not null)
        {
            _activity.Changed -= ActivityServiceChanged;
        }

        _activityTickerTimer?.Stop();
        _activityTickerTimer = null;
        if (_activityClockTimer is null)
        {
            return;
        }

        _activityClockTimer.Stop();
        _activityClockTimer.Tick -= OnActivityClockTimerTick;
        _activityClockTimer = null;
    }

    private void OnActivityClockTimerTick(object? sender, EventArgs args)
    {
        RefreshRelativeActivityTimestamps();
    }

    private void RefreshRelativeActivityTimestamps()
    {
        var now = DateTimeOffset.Now;
        if (CurrentActivityTicker is { } ticker)
        {
            var tickerTime = AgentActivityPresentation.FormatTimestamp(ticker.Message.Timestamp, now);
            if (!string.Equals(ticker.TimestampLabel, tickerTime, StringComparison.Ordinal))
            {
                CurrentActivityTicker = ticker with { TimestampLabel = tickerTime, };
            }
        }

        UpdateTimestampLabels(FilteredActivityMessages, now);
        if (!_isActivityPopupOpen)
        {
            return;
        }

        UpdateTimestampLabels(VisibleActivityMessages, now);
    }

    private static void UpdateTimestampLabels(AvaloniaList<AgentActivityItem> list, in DateTimeOffset now)
    {
        for (var index = 0; index < list.Count; index++)
        {
            var item = list[index];
            var label = AgentActivityPresentation.FormatTimestamp(item.Message.Timestamp, now);
            if (!string.Equals(item.TimestampLabel, label, StringComparison.Ordinal))
            {
                list[index] = item with { TimestampLabel = label, };
            }
        }
    }

    private void ActivityServiceChanged(object? sender, AgentActivityStateChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(() => ApplyActivityState(args.State));
    }

    private void ApplyActivityState(AgentActivityState state)
    {
        _allActivityMessages = state.Messages;
        HasAnyActivityMessages = _allActivityMessages.Count > 0;
        ActionRequiredActivityCount = _allActivityMessages.Count(item => item.Attention == AgentActivityAttention.ActionRequired);

        var newest = _allActivityMessages.Count > 0 ? _allActivityMessages[0] : null;
        if (newest is null)
        {
            _pendingTickerQueue.Clear();
            _lastBroadcastTickerId = null;
            CurrentActivityTicker = null;
        }
        else if (_lastBroadcastTickerId != newest.Id)
        {
            if (_lastBroadcastTickerId is null)
            {
                _lastBroadcastTickerId = newest.Id;
                _lastTickerSwitchAt = DateTimeOffset.UtcNow;
                CurrentActivityTicker = CreateActivityItem(newest);
            }
            else
            {
                _lastBroadcastTickerId = newest.Id;
                _pendingTickerQueue.Add(newest);
                TryAdvanceActivityTicker();
            }
        }
        else if (CurrentActivityTicker is { } current)
        {
            var updated = _allActivityMessages.FirstOrDefault(item => item.Id == current.Message.Id);
            CurrentActivityTicker = updated is null ? null : CreateActivityItem(updated);
        }

        RefreshFilteredActivityMessages();
    }

    private void TryAdvanceActivityTicker()
    {
        if (_isActivityTickerHovered || _pendingTickerQueue.Count == 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var elapsed = now - _lastTickerSwitchAt;
        if (elapsed < _activityTickerDwell)
        {
            EnsureActivityTickerTimer(_activityTickerDwell - elapsed);
            return;
        }

        var next = _pendingTickerQueue[0];
        _pendingTickerQueue.RemoveAt(0);
        if (_pendingTickerQueue.Count > 3)
        {
            next = _pendingTickerQueue[^1];
            _pendingTickerQueue.Clear();
        }

        _lastTickerSwitchAt = now;
        CurrentActivityTicker = CreateActivityItem(next);
        if (_pendingTickerQueue.Count == 0)
        {
            return;
        }

        EnsureActivityTickerTimer(_activityTickerDwell);
    }

    private void EnsureActivityTickerTimer(in TimeSpan delay)
    {
        _activityTickerTimer ??= new();
        _activityTickerTimer.Stop();
        _activityTickerTimer.Interval = delay < TimeSpan.FromMilliseconds(100) ? TimeSpan.FromMilliseconds(100) : delay;
        _activityTickerTimer.Tick -= OnActivityTickerTimerTick;
        _activityTickerTimer.Tick += OnActivityTickerTimerTick;
        _activityTickerTimer.Start();
    }

    private void OnActivityTickerTimerTick(object? sender, EventArgs args)
    {
        _activityTickerTimer?.Stop();
        TryAdvanceActivityTicker();
    }

    partial void OnActivitySearchQueryChanged(string value)
    {
        RefreshFilteredActivityMessages();
    }

    private void RefreshFilteredActivityMessages()
    {
        var query = ActivitySearchQuery.Trim();
        var items = new List<AgentActivityItem>(_allActivityMessages.Count);
        foreach (var message in _allActivityMessages)
        {
            var item = CreateActivityItem(message);
            if (string.IsNullOrEmpty(query) || AgentActivityPresentation.MatchesSearch(item, query))
            {
                items.Add(item);
            }
        }

        AgentActivityPresentation.Reconcile(FilteredActivityMessages, items);
        HasFilteredActivityMessages = FilteredActivityMessages.Count > 0;
        if (!_isActivityPopupOpen)
        {
            return;
        }

        if (VisibleActivityMessages.Count == 0)
        {
            if (FilteredActivityMessages.Count == 0)
            {
                _activityPopupLoadedAll = true;
                return;
            }

            _activityPopupLoadedAll = false;
            ScheduleActivityPopupBatch(_activityPopupLoadVersion, 0);
            return;
        }

        var version = ++_activityPopupLoadVersion;
        var visibleLimit = _activityPopupLoadedAll
            ? FilteredActivityMessages.Count
            : Math.Min(FilteredActivityMessages.Count, Math.Max(VisibleActivityMessages.Count + 1, 8));
        IReadOnlyList<AgentActivityItem> desiredVisible = visibleLimit == FilteredActivityMessages.Count
            ? FilteredActivityMessages
            : FilteredActivityMessages.Take(visibleLimit).ToArray();
        AgentActivityPresentation.Reconcile(VisibleActivityMessages, desiredVisible);
        if (VisibleActivityMessages.Count >= FilteredActivityMessages.Count)
        {
            _activityPopupLoadedAll = true;
            return;
        }

        _activityPopupLoadedAll = false;
        ScheduleActivityPopupBatch(version, VisibleActivityMessages.Count);
    }

    private void ScheduleActivityPopupBatch(long version, int startIndex)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_isActivityPopupOpen || version != _activityPopupLoadVersion || startIndex >= FilteredActivityMessages.Count)
            {
                return;
            }

            var batchSize = startIndex == 0 ? 8 : 12;
            var count = Math.Min(batchSize, FilteredActivityMessages.Count - startIndex);
            var batch = new AgentActivityItem[count];
            for (var index = 0; index < count; index++)
            {
                batch[index] = FilteredActivityMessages[startIndex + index];
            }

            VisibleActivityMessages.AddRange(batch);
            var nextIndex = startIndex + count;
            if (nextIndex >= FilteredActivityMessages.Count)
            {
                _activityPopupLoadedAll = true;
                return;
            }

            ScheduleActivityPopupBatch(version, nextIndex);
        }, DispatcherPriority.Background);
    }

    private AgentActivityItem CreateActivityItem(AgentActivityMessage message)
    {
        return AgentActivityPresentation.CreateItem(message, Browser.TryGetProjectAvatar(message.Target.Project));
    }

    private void RefreshActivityLocalization()
    {
        if (CurrentActivityTicker is { } current)
        {
            CurrentActivityTicker = CreateActivityItem(current.Message);
        }

        OnPropertyChanged(nameof(ActivityTickerText));
        OnPropertyChanged(nameof(ActivityStatusTooltip));
        RefreshFilteredActivityMessages();
    }

    private async Task ReconcileOpenWorkspaceAfterRestartAsync()
    {
        foreach (var registration in Browser.OpenProjectRegistrations)
        {
            if (!_reconciledRestartProjects.Add((registration.ProjectStateId, registration.Identity)))
            {
                continue;
            }

            try
            {
                await Browser.ReconcileProjectAfterRestartAsync(registration.Identity, CancellationToken.None)
                    .ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
            }
            catch (InvalidOperationException)
            {
            }
            catch (IOException)
            {
            }
        }
    }

    private async Task ReconcilePendingDecisionsActivityAsync()
    {
        if (_activity is null)
        {
            return;
        }

        var activeKeys = PendingDecisions
            .Select(item => $"proposal:{item.Decision.Context.WorkspaceId}:{item.Decision.Id}")
            .ToHashSet(StringComparer.Ordinal);
        try
        {
            await _activity.ReconcileActiveAttentionAsync("proposal:", activeKeys, CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException)
        {
        }
    }

    [RelayCommand]
    private void ClearActivitySearch()
    {
        ActivitySearchQuery = "";
    }

    [RelayCommand]
    private async Task ClearCompletedActivityAsync(CancellationToken cancellationToken)
    {
        if (_activity is null)
        {
            return;
        }

        await _activity.ClearCompletedAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ActivateActivityMessageAsync(AgentActivityItem? item)
    {
        if (item is null)
        {
            return;
        }

        if (_activity is not null && !item.Message.IsRead)
        {
            await _activity.MarkReadAsync(item.Message.Id, CancellationToken.None).ConfigureAwait(true);
        }

        if (!await Browser.NavigateToActivityTargetAsync(item.Message.Target).ConfigureAwait(true))
        {
            return;
        }

        ClearSecondaryViews();
        if (!item.Message.Target.OpenChat)
        {
            return;
        }

        ShowChat = true;
        if (item.Message.Target.ProposalId is null)
        {
            return;
        }

        ShowPendingDecisions = true;
    }

#if DEBUG
    internal void StartDebugActivityDemo(in CancellationToken cancellationToken)
    {
        if (_activity is null)
        {
            return;
        }

        _ = RunDebugActivityDemoAsync(cancellationToken);
    }

    private async Task RunDebugActivityDemoAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
            var step = 0;
            while (!cancellationToken.IsCancellationRequested)
            {
                var target = CreateDebugDemoTarget(step);
                var spec = _debugDemoSequence[step % _debugDemoSequence.Length];
                var message = new AgentActivityMessage(
                    Guid.NewGuid(),
                    default,
                    spec.Role,
                    spec.Kind,
                    spec.Attention,
                    target with
                    {
                        ObjectKind = spec.ObjectKind ?? target.ObjectKind,
                        ObjectId = spec.ObjectId ?? target.ObjectId,
                        ProposalId = spec.HasProposal ? Guid.NewGuid() : null,
                        ProposalRevision = spec.HasProposal ? ((step / _debugDemoSequence.Length) + 1) : null,
                        OpenChat = spec.OpenChat,
                    },
                    ReplacementKey: spec.ReplacementKey,
                    SubjectTitle: spec.Title,
                    Detail: spec.Detail,
                    Count: spec.Count,
                    IsSample: true);
                await _activity!.PublishAsync(message, cancellationToken).ConfigureAwait(false);
                step++;
                await Task.Delay(TimeSpan.FromSeconds(step < 12 ? 4 : 8), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static readonly DebugDemoSpec[] _debugDemoSequence =
    [
        new(AgentActivityRole.Planner, AgentActivityEventKind.TasksPrepared, AgentActivityAttention.Informational,
            Count: 3),
        new(AgentActivityRole.Implementer, AgentActivityEventKind.TaskStarted, AgentActivityAttention.Informational,
            Title: "Implement status bar activity ticker"),
        new(AgentActivityRole.Architect, AgentActivityEventKind.ProposalPendingApproval, AgentActivityAttention.ActionRequired,
            Title: "Publish issue draft v1", ReplacementKey: "debug-demo:proposal-1", HasProposal: true, OpenChat: true),
        new(AgentActivityRole.Planner, AgentActivityEventKind.IssueAnalysisNeedsInput, AgentActivityAttention.ActionRequired,
            Title: "Clarify edge case tolerance", ReplacementKey: "debug-demo:issue-12", Count: 2,
            ObjectKind: ProjectObjectKind.Issue, ObjectId: 12, OpenChat: true),
        new(AgentActivityRole.Coordinator, AgentActivityEventKind.TaskResumedAfterRestart, AgentActivityAttention.Informational,
            Title: "Wire scheduler recovery", Detail: "Slice 2 · Green"),
        new(AgentActivityRole.Architect, AgentActivityEventKind.ProposalPendingApproval, AgentActivityAttention.ActionRequired,
            Title: "Publish issue draft v2", ReplacementKey: "debug-demo:proposal-1", HasProposal: true, OpenChat: true),
        new(AgentActivityRole.Reviewer, AgentActivityEventKind.ChatReplyReceived, AgentActivityAttention.Informational,
            OpenChat: true),
        new(AgentActivityRole.Implementer, AgentActivityEventKind.TaskCompleted, AgentActivityAttention.Informational,
            Title: "Fix tolerance in surface comparison"),
    ];

    private sealed record DebugDemoSpec(
        AgentActivityRole Role,
        AgentActivityEventKind Kind,
        AgentActivityAttention Attention,
        string? Title = null,
        string? Detail = null,
        int? Count = null,
        string? ReplacementKey = null,
        ProjectObjectKind? ObjectKind = null,
        int? ObjectId = null,
        bool HasProposal = false,
        bool OpenChat = false);

    private AgentActivityTarget CreateDebugDemoTarget(int step)
    {
        var openProjects = Browser.OpenProjectRegistrations;
        if (!string.IsNullOrWhiteSpace(Browser.RootDirectory) && openProjects.Count > 0)
        {
            var project = openProjects[step % openProjects.Count];
            return new(
                Browser.RootDirectory,
                project.ProjectStateId,
                project.Identity,
                project.LastKnownFullName ?? $"{project.Identity.Provider} #{project.Identity.RepositoryId}",
                ProjectObjectKind.Task,
                (step % 4) + 1);
        }

        string[] names = ["TedToolkit/Geometry", "TedToolkit/DevAgents", "TedToolkit/Orchestration",];
        var chosen = names[step % names.Length];
        return new(
            "",
            Guid.Empty,
            new(RepositoryPlatform.GitHub, new("https://api.github.com/"), 100 + (step % names.Length)),
            chosen,
            ProjectObjectKind.Task,
            (step % 5) + 1);
    }
#endif
}