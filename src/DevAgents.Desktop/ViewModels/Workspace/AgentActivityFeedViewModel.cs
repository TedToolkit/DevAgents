// -----------------------------------------------------------------------
// <copyright file="AgentActivityFeedViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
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

internal sealed partial class AgentActivityFeedViewModel : ObservableObject, IDisposable
{
    private const int ACTIVITY_PAGE_SIZE = 12;

    private static readonly TimeSpan _activityTickerDwell = TimeSpan.FromSeconds(3);

    private readonly IAgentActivityService? _activity;

    private readonly WorkspaceBrowserViewModel _browser;

    private readonly Func<IReadOnlyList<ChatDecisionItem>> _getPendingDecisions;

    private readonly Action<ChatContext> _markChatScopeUnread;

    private readonly Action _clearSecondaryViews;

    private readonly Action<bool> _setShowChat;

    private readonly Action<bool> _setShowPendingDecisions;

    private readonly BackgroundOperationScope _backgroundScope = new();

    private readonly HashSet<(Guid ProjectStateId, RepositoryIdentity Identity)> _reconciledRestartProjects = [];

    private readonly List<AgentActivityMessage> _pendingTickerQueue = [];

    private IReadOnlyList<AgentActivityMessage> _allActivityMessages = [];

    private DispatcherTimer? _activityTickerTimer;

    private DispatcherTimer? _activityClockTimer;

    private DateTimeOffset _lastTickerSwitchAt = DateTimeOffset.MinValue;

    private Guid? _lastBroadcastTickerId;

    private bool _isActivityTickerHovered;

    private bool _isActivityPopupOpen;

    public AgentActivityFeedViewModel(
        IAgentActivityService? activity,
        WorkspaceBrowserViewModel browser,
        Func<IReadOnlyList<ChatDecisionItem>> getPendingDecisions,
        Action<ChatContext> markChatScopeUnread,
        Action clearSecondaryViews,
        Action<bool> setShowChat,
        Action<bool> setShowPendingDecisions)
    {
        ArgumentNullException.ThrowIfNull(browser);
        ArgumentNullException.ThrowIfNull(getPendingDecisions);
        ArgumentNullException.ThrowIfNull(markChatScopeUnread);
        ArgumentNullException.ThrowIfNull(clearSecondaryViews);
        ArgumentNullException.ThrowIfNull(setShowChat);
        ArgumentNullException.ThrowIfNull(setShowPendingDecisions);

        _activity = activity;
        _browser = browser;
        _getPendingDecisions = getPendingDecisions;
        _markChatScopeUnread = markChatScopeUnread;
        _clearSecondaryViews = clearSecondaryViews;
        _setShowChat = setShowChat;
        _setShowPendingDecisions = setShowPendingDecisions;
    }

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

    public void Dispose()
    {
        Detach();
        _backgroundScope.Dispose();
    }

    internal void Initialize()
    {
        if (_activity is not null)
        {
            _activity.Changed += ActivityServiceChanged;
            ApplyActivityState(_activity.State);
        }

        _activityClockTimer = new() { Interval = TimeSpan.FromSeconds(5), };
        _activityClockTimer.Tick += OnActivityClockTimerTick;
        _activityClockTimer.Start();

        _browser.PropertyChanged += OnBrowserPropertyChanged;
        if (!_browser.IsOpen || _browser.IsDiscovering)
        {
            return;
        }

        _backgroundScope.Run(_ => ReconcileOpenWorkspaceAfterRestartAsync());
    }

    internal void Detach()
    {
        _browser.PropertyChanged -= OnBrowserPropertyChanged;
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

    internal void SetTickerHovered(bool hovered)
    {
        _isActivityTickerHovered = hovered;
        if (hovered)
        {
            return;
        }

        TryAdvanceActivityTicker();
    }

    internal void OpenPopup()
    {
        _isActivityPopupOpen = true;
        ShowLatestPage();
    }

    internal void ClosePopup()
    {
        _isActivityPopupOpen = false;
        VisibleActivityMessages.Clear();
    }

    internal bool LoadEarlierMessages()
    {
        var end = FilteredActivityMessages.Count - VisibleActivityMessages.Count;
        if (!_isActivityPopupOpen || end <= 0)
        {
            return false;
        }

        var start = Math.Max(0, end - ACTIVITY_PAGE_SIZE);
        VisibleActivityMessages.InsertRange(0, FilteredActivityMessages.Skip(start).Take(end - start).ToArray());
        return true;
    }

    internal void RefreshLocalization()
    {
        if (CurrentActivityTicker is { } current)
        {
            CurrentActivityTicker = CreateActivityItem(current.Message);
        }

        OnPropertyChanged(nameof(ActivityTickerText));
        OnPropertyChanged(nameof(ActivityStatusTooltip));
        RefreshFilteredActivityMessages();
    }

    internal async Task ReconcilePendingDecisionsAsync()
    {
        if (_activity is null)
        {
            return;
        }

        var activeKeys = _getPendingDecisions()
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
        if (item is not { IsSuperseded: false, })
        {
            return;
        }

        if (_activity is not null && !item.Message.IsRead)
        {
            await _activity.MarkReadAsync(item.Message.Id, CancellationToken.None).ConfigureAwait(true);
        }

        if (!await _browser.NavigateToActivityTargetAsync(item.Message.Target).ConfigureAwait(true))
        {
            return;
        }

        _clearSecondaryViews();
        if (!item.Message.Target.OpenChat)
        {
            return;
        }

        _setShowChat(true);
        if (item.Message.Target.ProposalId is null)
        {
            return;
        }

        _setShowPendingDecisions(true);
    }

    partial void OnActivitySearchQueryChanged(string value)
    {
        RefreshFilteredActivityMessages(resetPage: true);
    }

    private void OnBrowserPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(_browser.OpenProjectRegistrations))
        {
            return;
        }

        _backgroundScope.Run(_ => ReconcileOpenWorkspaceAfterRestartAsync());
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
                if (newest.EventKind is AgentActivityEventKind.ChatReplyReceived
                    or AgentActivityEventKind.ProposalPendingApproval)
                {
                    var replyScope = new ChatContext(
                        newest.Target.ProjectStateId,
                        newest.Target.Project,
                        TaskId: newest.Target.ObjectKind == ProjectObjectKind.Task ? newest.Target.ObjectId : null,
                        PreparationId: newest.Target.PreparationId,
                        IssueId: newest.Target.ObjectKind == ProjectObjectKind.Issue ? newest.Target.ObjectId : null);
                    _markChatScopeUnread(replyScope);
                }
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

    private void RefreshFilteredActivityMessages(bool resetPage = false)
    {
        var query = ActivitySearchQuery.Trim();
        var items = new List<AgentActivityItem>(_allActivityMessages.Count);

        // Chronological order (oldest -> newest at bottom) so newest logs appear at the bottom like Chat.
        for (var index = _allActivityMessages.Count - 1; index >= 0; index--)
        {
            var item = CreateActivityItem(_allActivityMessages[index]);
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

        if (resetPage || VisibleActivityMessages.Count == 0)
        {
            ShowLatestPage();
            return;
        }

        // Keep the loaded history when live messages arrive or existing entries are updated.
        var first = VisibleActivityMessages[0].Message.Id;
        var start = items.FindIndex(item => item.Message.Id == first);
        if (start < 0)
        {
            start = Math.Max(0, items.Count - Math.Max(ACTIVITY_PAGE_SIZE, VisibleActivityMessages.Count));
        }

        AgentActivityPresentation.Reconcile(VisibleActivityMessages, items.GetRange(start, items.Count - start));
    }

    private void ShowLatestPage()
    {
        AgentActivityPresentation.Reconcile(VisibleActivityMessages, FilteredActivityMessages.TakeLast(ACTIVITY_PAGE_SIZE).ToArray());
    }

    private AgentActivityItem CreateActivityItem(AgentActivityMessage message)
    {
        return AgentActivityPresentation.CreateItem(message, _browser.TryGetProjectAvatar(message.Target.Project));
    }

    private async Task ReconcileOpenWorkspaceAfterRestartAsync()
    {
        var root = _browser.RootDirectory;
        foreach (var registration in _browser.OpenProjectRegistrations)
        {
            if (root != _browser.RootDirectory)
            {
                return;
            }

            var key = (registration.ProjectStateId, registration.Identity);
            if (!_reconciledRestartProjects.Add(key))
            {
                continue;
            }

            try
            {
                await _browser.ReconcileProjectAfterRestartAsync(registration.Identity, _backgroundScope.Token)
                    .ConfigureAwait(true);
            }
            catch (Exception exception) when (exception is OperationCanceledException or InvalidOperationException or IOException)
            {
                _reconciledRestartProjects.Remove(key);
            }
        }
    }
}