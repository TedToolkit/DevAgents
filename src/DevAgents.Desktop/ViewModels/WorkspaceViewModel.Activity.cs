// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.Activity.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Globalization;

using Avalonia.Collections;
using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    private static readonly TimeSpan _activityTickerDwell = TimeSpan.FromSeconds(3);

    private readonly HashSet<(Guid ProjectStateId, RepositoryIdentity Identity)> _reconciledRestartProjects = [];

    private readonly List<AgentActivityMessage> _pendingTickerQueue = [];

    private IReadOnlyList<AgentActivityMessage> _allActivityMessages = [];

    private DispatcherTimer? _activityTickerTimer;

    private DateTimeOffset _lastTickerSwitchAt = DateTimeOffset.MinValue;

    private Guid? _lastBroadcastTickerId;

    private bool _isActivityTickerHovered;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActivityTicker))]
    [NotifyPropertyChangedFor(nameof(ActivityTickerText))]
    [NotifyPropertyChangedFor(nameof(ActivityStatusTooltip))]
    public partial AgentActivityItem? CurrentActivityTicker { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActionRequiredActivity))]
    public partial int ActionRequiredActivityCount { get; set; }

    [ObservableProperty]
    public partial int UnreadActivityCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActivitySearchQuery))]
    public partial string ActivitySearchQuery { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActivityNavigationDiagnostic))]
    public partial string ActivityNavigationDiagnostic { get; set; } = "";

    [ObservableProperty]
    public partial bool HasFilteredActivityMessages { get; set; }

    [ObservableProperty]
    public partial bool HasAnyActivityMessages { get; set; }

    private bool _isActivityPopupOpen;

    private bool _activityPopupLoadedAll;

    private long _activityPopupLoadVersion;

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

    public bool HasActionRequiredActivity
    {
        get
        {
            return ActionRequiredActivityCount > 0;
        }
    }

    public bool HasActivitySearchQuery
    {
        get
        {
            return !string.IsNullOrWhiteSpace(ActivitySearchQuery);
        }
    }

    public bool HasActivityNavigationDiagnostic
    {
        get
        {
            return !string.IsNullOrWhiteSpace(ActivityNavigationDiagnostic);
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

    private void InitializeActivityFeed()
    {
        if (_activity is not null)
        {
            _activity.Changed += ActivityServiceChanged;
            ApplyActivityState(_activity.State);
        }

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
        UnreadActivityCount = _allActivityMessages.Count(item => !item.IsRead);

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
        var items = new List<AgentActivityItem>();
        foreach (var message in _allActivityMessages)
        {
            var item = CreateActivityItem(message);
            if (!string.IsNullOrEmpty(query) && !MatchesSearch(item, query))
            {
                continue;
            }

            items.Add(item);
        }

        ReconcileActivityList(FilteredActivityMessages, items);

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
        ReconcileActivityList(VisibleActivityMessages, desiredVisible);
        if (VisibleActivityMessages.Count >= FilteredActivityMessages.Count)
        {
            _activityPopupLoadedAll = true;
            return;
        }

        _activityPopupLoadedAll = false;
        ScheduleActivityPopupBatch(version, VisibleActivityMessages.Count);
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

    private static void ReconcileActivityList(AvaloniaList<AgentActivityItem> target, IReadOnlyList<AgentActivityItem> desired)
    {
        var desiredIds = desired.Select(item => item.Message.Id).ToHashSet();
        for (var index = target.Count - 1; index >= 0; index--)
        {
            if (!desiredIds.Contains(target[index].Message.Id))
            {
                target.RemoveAt(index);
            }
        }

        var indexById = new Dictionary<Guid, int>(target.Count);
        for (var index = 0; index < target.Count; index++)
        {
            indexById[target[index].Message.Id] = index;
        }

        for (var index = 0; index < desired.Count; index++)
        {
            var item = desired[index];
            var id = item.Message.Id;
            if (index < target.Count && target[index].Message.Id == id)
            {
                if (!Equals(target[index], item))
                {
                    target[index] = item;
                }

                continue;
            }

            if (indexById.TryGetValue(id, out var existingIndex) && existingIndex > index)
            {
                target.Move(existingIndex, index);
                if (!Equals(target[index], item))
                {
                    target[index] = item;
                }

                for (var update = index; update <= existingIndex; update++)
                {
                    indexById[target[update].Message.Id] = update;
                }

                continue;
            }

            target.Insert(index, item);
            for (var update = index; update < target.Count; update++)
            {
                indexById[target[update].Message.Id] = update;
            }
        }
    }

    private static bool MatchesSearch(AgentActivityItem item, string query)
    {
        return item.ProjectName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.ObjectReference.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.AgentRoleLabel.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.ActionLabel.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.PrimaryText.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.CodeDetail.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.Summary.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private AgentActivityItem CreateActivityItem(AgentActivityMessage message)
    {
        var projectName = ShortProjectName(message.Target.ProjectName);
        var objectRef = FormatObjectReference(message.Target);
        var roleLabel = LocalizeRole(message.AgentRole);
        var (actionLabel, primaryText, codeDetail) = BuildStructuredParts(message);
        var summary = LocalizeSummary(message);
        var localTime = message.Timestamp.ToLocalTime();
        var timestamp = localTime.Date == DateTimeOffset.Now.Date
            ? localTime.ToString("HH:mm", CultureInfo.CurrentCulture)
            : localTime.ToString("MM/dd HH:mm", CultureInfo.CurrentCulture);
        var fullTimestamp = localTime.ToString("g", CultureInfo.CurrentCulture);
        var ticker = BuildTickerText(actionLabel, primaryText, summary);
        var tooltip = string.IsNullOrEmpty(objectRef)
            ? Localization.Activity.TooltipSentence(
                project: projectName,
                role: roleLabel,
                time: timestamp,
                summary: summary)
            : Localization.Activity.TooltipSentenceWithRef(
                project: projectName,
                target: objectRef,
                role: roleLabel,
                time: timestamp,
                summary: summary);
        var badge = message.Attention switch
        {
            AgentActivityAttention.ActionRequired => Localization.Activity.BadgeActionRequired,
            AgentActivityAttention.Resolved => Localization.Activity.BadgeResolved,
            AgentActivityAttention.Superseded => Localization.Activity.BadgeSuperseded,
            _ => "",
        };
        var statusIcon = message.Attention switch
        {
            AgentActivityAttention.ActionRequired => MaterialIconKind.AlertCircleOutline,
            AgentActivityAttention.Resolved => MaterialIconKind.CheckCircleOutline,
            AgentActivityAttention.Superseded => MaterialIconKind.History,
            _ => MaterialIconKind.MessageTextOutline,
        };
        var projectIcon = ResolveProjectIcon(message.Target.Project.Provider);
        var roleIcon = ResolveRoleIcon(message.AgentRole);
        var actionIcon = ResolveActionIcon(message.EventKind);
        var projectAvatar = Browser.TryGetProjectAvatar(message.Target.Project);
        var canNavigate = !string.IsNullOrWhiteSpace(message.Target.WorkspaceRoot);
        return new(
            message,
            projectName,
            objectRef,
            roleLabel,
            actionLabel,
            primaryText,
            codeDetail,
            summary,
            timestamp,
            fullTimestamp,
            ticker,
            tooltip,
            badge,
            statusIcon,
            projectIcon,
            roleIcon,
            actionIcon,
            projectAvatar,
            canNavigate);
    }

    private static string BuildTickerText(string actionLabel, string primaryText, string summary)
    {
        if (!string.IsNullOrWhiteSpace(primaryText))
        {
            return primaryText;
        }

        return string.IsNullOrWhiteSpace(actionLabel) ? summary : actionLabel;
    }

    private static (string ActionLabel, string PrimaryText, string CodeDetail) BuildStructuredParts(AgentActivityMessage message)
    {
        var title = message.SubjectTitle?.Trim() ?? "";
        var count = (message.Count ?? 0).ToString(CultureInfo.CurrentCulture);
        var stage = message.Detail?.Trim() ?? "";
        var actionLabel = message.EventKind switch
        {
            AgentActivityEventKind.IssueDefinitionGenerated => Localization.Activity.ActionGenerated,
            AgentActivityEventKind.IssueAnalysisNeedsInput => Localization.Activity.ActionNeedsClarification,
            AgentActivityEventKind.IssueAnalysisFailed => Localization.Activity.ActionFailed,
            AgentActivityEventKind.TasksPrepared => Localization.Activity.ActionPreparedCount(count),
            AgentActivityEventKind.TaskPreparationNeedsInput => Localization.Activity.ActionNeedsClarification,
            AgentActivityEventKind.TaskPreparationFailed => Localization.Activity.ActionFailed,
            AgentActivityEventKind.TaskStarted => Localization.Activity.ActionStarted,
            AgentActivityEventKind.TaskPaused => Localization.Activity.ActionPaused,
            AgentActivityEventKind.TaskResumed => Localization.Activity.ActionResumed,
            AgentActivityEventKind.TaskCanceled => Localization.Activity.ActionCanceled,
            AgentActivityEventKind.TaskRetried => Localization.Activity.ActionRetried,
            AgentActivityEventKind.TaskCompleted => Localization.Activity.ActionCompleted,
            AgentActivityEventKind.TaskFailed => Localization.Activity.ActionFailed,
            AgentActivityEventKind.ProposalPendingApproval => Localization.Activity.ActionNeedsApproval,
            AgentActivityEventKind.ProposalApproved => Localization.Activity.ActionApproved,
            AgentActivityEventKind.ProposalRejected => Localization.Activity.ActionRejected,
            AgentActivityEventKind.ProposalSuperseded => Localization.Activity.ActionSuperseded,
            AgentActivityEventKind.ChatReplyReceived => Localization.Activity.ActionReplied,
            AgentActivityEventKind.TaskResumedAfterRestart => Localization.Activity.ActionResumed,
            AgentActivityEventKind.TaskRecoveryNeedsAttention => Localization.Activity.ActionRecovery,
            _ => "",
        };
        var primaryText = message.EventKind == AgentActivityEventKind.ChatReplyReceived && string.IsNullOrEmpty(title)
            ? Localization.Activity.ActionChatLabel
            : title;
        return (actionLabel, primaryText, stage);
    }

    private static MaterialIconKind ResolveProjectIcon(RepositoryPlatform provider)
    {
        return provider switch
        {
            RepositoryPlatform.GitHub => MaterialIconKind.Github,
            RepositoryPlatform.GitLab => MaterialIconKind.Gitlab,
            _ => MaterialIconKind.FolderOutline,
        };
    }

    private static MaterialIconKind ResolveRoleIcon(AgentActivityRole role)
    {
        return role switch
        {
            AgentActivityRole.Coordinator => MaterialIconKind.AccountTieOutline,
            AgentActivityRole.Architect => MaterialIconKind.CompassOutline,
            AgentActivityRole.Planner => MaterialIconKind.FormatListChecks,
            AgentActivityRole.Implementer => MaterialIconKind.CodeBraces,
            AgentActivityRole.Reviewer => MaterialIconKind.EyeCheckOutline,
            AgentActivityRole.Discovery => MaterialIconKind.Telescope,
            _ => MaterialIconKind.RobotOutline,
        };
    }

    private static MaterialIconKind ResolveActionIcon(AgentActivityEventKind eventKind)
    {
        return eventKind switch
        {
            AgentActivityEventKind.IssueDefinitionGenerated => MaterialIconKind.FileDocumentCheckOutline,
            AgentActivityEventKind.IssueAnalysisNeedsInput
                or AgentActivityEventKind.TaskPreparationNeedsInput => MaterialIconKind.CommentQuestionOutline,
            AgentActivityEventKind.IssueAnalysisFailed
                or AgentActivityEventKind.TaskPreparationFailed
                or AgentActivityEventKind.TaskFailed => MaterialIconKind.AlertCircleOutline,
            AgentActivityEventKind.TasksPrepared => MaterialIconKind.PlaylistCheck,
            AgentActivityEventKind.TaskStarted => MaterialIconKind.PlayCircleOutline,
            AgentActivityEventKind.TaskPaused => MaterialIconKind.PauseCircleOutline,
            AgentActivityEventKind.TaskResumed => MaterialIconKind.PlayOutline,
            AgentActivityEventKind.TaskCanceled => MaterialIconKind.Cancel,
            AgentActivityEventKind.TaskRetried => MaterialIconKind.Refresh,
            AgentActivityEventKind.TaskCompleted => MaterialIconKind.CheckCircleOutline,
            AgentActivityEventKind.ProposalPendingApproval => MaterialIconKind.Gavel,
            AgentActivityEventKind.ProposalApproved => MaterialIconKind.CheckDecagramOutline,
            AgentActivityEventKind.ProposalRejected => MaterialIconKind.CloseCircleOutline,
            AgentActivityEventKind.ProposalSuperseded => MaterialIconKind.History,
            AgentActivityEventKind.ChatReplyReceived => MaterialIconKind.MessageReplyTextOutline,
            AgentActivityEventKind.TaskResumedAfterRestart => MaterialIconKind.Restart,
            AgentActivityEventKind.TaskRecoveryNeedsAttention => MaterialIconKind.AlertOutline,
            _ => MaterialIconKind.InformationOutline,
        };
    }

    private static string ShortProjectName(string fullName)
    {
        var slash = fullName.LastIndexOf('/', StringComparison.Ordinal);
        return slash >= 0 && slash < fullName.Length - 1 ? fullName[(slash + 1)..] : fullName;
    }

    private static string FormatObjectReference(AgentActivityTarget target)
    {
        if (target.ObjectKind is not { } kind || target.ObjectId is not { } id)
        {
            return "";
        }

        var prefix = kind switch
        {
            ProjectObjectKind.Issue => "#",
            ProjectObjectKind.Task => "&",
            ProjectObjectKind.Review => "!",
            _ => "",
        };
        return $"{prefix}{Math.Abs(id)}";
    }

    private static string LocalizeRole(AgentActivityRole role)
    {
        return role switch
        {
            AgentActivityRole.Coordinator => Localization.Activity.RoleCoordinator,
            AgentActivityRole.Architect => Localization.Activity.RoleArchitect,
            AgentActivityRole.Planner => Localization.Activity.RolePlanner,
            AgentActivityRole.Implementer => Localization.Activity.RoleImplementer,
            AgentActivityRole.Reviewer => Localization.Activity.RoleReviewer,
            AgentActivityRole.Discovery => Localization.Activity.RoleDiscovery,
            _ => Localization.Activity.RoleSystem,
        };
    }

    private static string LocalizeSummary(AgentActivityMessage message)
    {
        var title = message.SubjectTitle ?? "";
        var count = (message.Count ?? 0).ToString(CultureInfo.CurrentCulture);
        var stage = message.Detail ?? "";
        return message.EventKind switch
        {
            AgentActivityEventKind.IssueDefinitionGenerated => Localization.Activity.EventIssueDefinitionGenerated(title),
            AgentActivityEventKind.IssueAnalysisNeedsInput => Localization.Activity.EventIssueAnalysisNeedsInput(count, title),
            AgentActivityEventKind.IssueAnalysisFailed => Localization.Activity.EventIssueAnalysisFailed(title),
            AgentActivityEventKind.TasksPrepared => Localization.Activity.EventTasksPrepared(count),
            AgentActivityEventKind.TaskPreparationNeedsInput => Localization.Activity.EventTaskPreparationNeedsInput(count),
            AgentActivityEventKind.TaskPreparationFailed => Localization.Activity.EventTaskPreparationFailed,
            AgentActivityEventKind.TaskStarted => Localization.Activity.EventTaskStarted(title),
            AgentActivityEventKind.TaskPaused => Localization.Activity.EventTaskPaused(title),
            AgentActivityEventKind.TaskResumed => Localization.Activity.EventTaskResumed(title),
            AgentActivityEventKind.TaskCanceled => Localization.Activity.EventTaskCanceled(title),
            AgentActivityEventKind.TaskRetried => Localization.Activity.EventTaskRetried(title),
            AgentActivityEventKind.TaskCompleted => Localization.Activity.EventTaskCompleted(title),
            AgentActivityEventKind.TaskFailed => Localization.Activity.EventTaskFailed(title),
            AgentActivityEventKind.ProposalPendingApproval => Localization.Activity.EventProposalPendingApproval(title),
            AgentActivityEventKind.ProposalApproved => Localization.Activity.EventProposalApproved(title),
            AgentActivityEventKind.ProposalRejected => Localization.Activity.EventProposalRejected(title),
            AgentActivityEventKind.ProposalSuperseded => Localization.Activity.EventProposalSuperseded(title),
            AgentActivityEventKind.ChatReplyReceived => Localization.Activity.EventChatReplyReceived,
            AgentActivityEventKind.TaskResumedAfterRestart => Localization.Activity.EventTaskResumedAfterRestart(stage, title),
            AgentActivityEventKind.TaskRecoveryNeedsAttention => Localization.Activity.EventTaskRecoveryNeedsAttention(stage, title),
            _ => title,
        };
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

        ActivityNavigationDiagnostic = "";
        if (_activity is not null && !item.Message.IsRead)
        {
            await _activity.MarkReadAsync(item.Message.Id, CancellationToken.None).ConfigureAwait(true);
        }

        var navigated = await Browser.NavigateToActivityTargetAsync(item.Message.Target).ConfigureAwait(true);
        if (!navigated)
        {
            ActivityNavigationDiagnostic = Localization.Activity.TargetUnavailable;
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
                var message = (step % 8) switch
                {
                    0 => new AgentActivityMessage(
                        Guid.NewGuid(),
                        default,
                        AgentActivityRole.Planner,
                        AgentActivityEventKind.TasksPrepared,
                        AgentActivityAttention.Informational,
                        target,
                        Count: 3,
                        IsSample: true),
                    1 => new AgentActivityMessage(
                        Guid.NewGuid(),
                        default,
                        AgentActivityRole.Implementer,
                        AgentActivityEventKind.TaskStarted,
                        AgentActivityAttention.Informational,
                        target,
                        SubjectTitle: "Implement status bar activity ticker",
                        IsSample: true),
                    2 => new AgentActivityMessage(
                        Guid.NewGuid(),
                        default,
                        AgentActivityRole.Architect,
                        AgentActivityEventKind.ProposalPendingApproval,
                        AgentActivityAttention.ActionRequired,
                        target with { ProposalId = Guid.NewGuid(), ProposalRevision = 1, OpenChat = true, },
                        ReplacementKey: "debug-demo:proposal-1",
                        SubjectTitle: "Publish issue draft v1",
                        IsSample: true),
                    3 => new AgentActivityMessage(
                        Guid.NewGuid(),
                        default,
                        AgentActivityRole.Planner,
                        AgentActivityEventKind.IssueAnalysisNeedsInput,
                        AgentActivityAttention.ActionRequired,
                        target with { ObjectKind = ProjectObjectKind.Issue, ObjectId = 12, OpenChat = true, },
                        ReplacementKey: "debug-demo:issue-12",
                        SubjectTitle: "Clarify edge case tolerance",
                        Count: 2,
                        IsSample: true),
                    4 => new AgentActivityMessage(
                        Guid.NewGuid(),
                        default,
                        AgentActivityRole.Coordinator,
                        AgentActivityEventKind.TaskResumedAfterRestart,
                        AgentActivityAttention.Informational,
                        target,
                        SubjectTitle: "Wire scheduler recovery",
                        Detail: "Slice 2 · Green",
                        IsSample: true),
                    5 => new AgentActivityMessage(
                        Guid.NewGuid(),
                        default,
                        AgentActivityRole.Architect,
                        AgentActivityEventKind.ProposalPendingApproval,
                        AgentActivityAttention.ActionRequired,
                        target with { ProposalId = Guid.NewGuid(), ProposalRevision = 2, OpenChat = true, },
                        ReplacementKey: "debug-demo:proposal-1",
                        SubjectTitle: "Publish issue draft v2",
                        IsSample: true),
                    6 => new AgentActivityMessage(
                        Guid.NewGuid(),
                        default,
                        AgentActivityRole.Reviewer,
                        AgentActivityEventKind.ChatReplyReceived,
                        AgentActivityAttention.Informational,
                        target with { OpenChat = true, },
                        IsSample: true),
                    _ => new AgentActivityMessage(
                        Guid.NewGuid(),
                        default,
                        AgentActivityRole.Implementer,
                        AgentActivityEventKind.TaskCompleted,
                        AgentActivityAttention.Informational,
                        target,
                        SubjectTitle: "Fix tolerance in surface comparison",
                        IsSample: true),
                };

                await _activity!.PublishAsync(message, cancellationToken).ConfigureAwait(false);
                step++;
                await Task.Delay(TimeSpan.FromSeconds(step < 12 ? 4 : 8), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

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