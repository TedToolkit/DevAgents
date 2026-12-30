// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.Sessions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    private static readonly ChatContext _aggregatePlaceholderContext = new(
        Guid.Empty,
        new(RepositoryPlatform.GitHub, new("https://api.github.com/"), 0));

    private readonly HashSet<ChatConversationKey> _unreadChatKeys = [];

    private IReadOnlyList<ActiveChatSessionSummary> _activeChatSessionSummaries = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveAgentWork))]
    [NotifyPropertyChangedFor(nameof(HasAnySessionPopupContent))]
    [NotifyPropertyChangedFor(nameof(ActiveWorkCount))]
    [NotifyPropertyChangedFor(nameof(HasAgentSessionHighlights))]
    [NotifyPropertyChangedFor(nameof(AgentSessionsTooltip))]
    public partial IReadOnlyList<ActiveAgentWorkItem> ActiveAgentWorkItems { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveChatSessions))]
    [NotifyPropertyChangedFor(nameof(HasAnySessionPopupContent))]
    [NotifyPropertyChangedFor(nameof(ActiveChatSessionCount))]
    [NotifyPropertyChangedFor(nameof(PendingChatAttentionCount))]
    [NotifyPropertyChangedFor(nameof(HasPendingChatAttention))]
    [NotifyPropertyChangedFor(nameof(HasAgentSessionHighlights))]
    [NotifyPropertyChangedFor(nameof(AgentSessionsBadgeText))]
    [NotifyPropertyChangedFor(nameof(HasAgentSessionsBadgeText))]
    [NotifyPropertyChangedFor(nameof(AgentSessionsTooltip))]
    public partial IReadOnlyList<ActiveChatSessionItem> ActiveChatSessions { get; set; } = [];

    public AgentRoleAssignmentViewModel ApplicationChatAgentRole { get; private set; } = null!;

    public AgentRoleAssignmentViewModel ApplicationPrepareAgentRole { get; private set; } = null!;

    public AgentRoleAssignmentViewModel ApplicationValidationAgentRole { get; private set; } = null!;

    public AgentRoleAssignmentViewModel ApplicationDeveloperAgentRole { get; private set; } = null!;

    public AgentRoleAssignmentViewModel ApplicationReviewerAgentRole { get; private set; } = null!;

    public bool HasActiveAgentWork
    {
        get
        {
            return ActiveAgentWorkItems.Count > 0;
        }
    }

    public bool HasActiveChatSessions
    {
        get
        {
            return ActiveChatSessions.Count > 0;
        }
    }

    public bool HasAnySessionPopupContent
    {
        get
        {
            return HasActiveAgentWork || HasActiveChatSessions;
        }
    }

    public int ActiveWorkCount
    {
        get
        {
            return ActiveAgentWorkItems.Count;
        }
    }

    public int ActiveChatSessionCount
    {
        get
        {
            return ActiveChatSessions.Count;
        }
    }

    public int UnreadChatReplyCount
    {
        get
        {
            return _unreadChatKeys.Count;
        }
    }

    public bool HasUnreadChatReplies
    {
        get
        {
            return _unreadChatKeys.Count > 0;
        }
    }

    public int WaitingChatCount
    {
        get
        {
            return _chatStore.InFlight.Count;
        }
    }

    public bool HasWaitingChats
    {
        get
        {
            return _chatStore.InFlight.Count > 0;
        }
    }

    public int PendingChatAttentionCount
    {
        get
        {
            return Math.Max(PendingDecisionCount, ActiveChatSessions.Count(item => item.HasPendingDecision));
        }
    }

    public bool HasPendingChatAttention
    {
        get
        {
            return PendingChatAttentionCount > 0;
        }
    }

    public bool HasAgentSessionHighlights
    {
        get
        {
            return HasActiveAgentWork || HasUnreadChatReplies || HasPendingChatAttention;
        }
    }

    public string AgentSessionsBadgeText
    {
        get
        {
            return ActiveChatSessionCount > 0
                ? ActiveChatSessionCount.ToString(CultureInfo.CurrentCulture)
                : "";
        }
    }

    public bool HasAgentSessionsBadgeText
    {
        get
        {
            return !string.IsNullOrEmpty(AgentSessionsBadgeText);
        }
    }

    public string AgentSessionsTooltip
    {
        get
        {
            if (!HasActiveAgentWork && !HasActiveChatSessions && !HasUnreadChatReplies)
            {
                return Localization.StatusBar.AgentSessionsTooltipIdle;
            }

            if (HasUnreadChatReplies)
            {
                return Localization.StatusBar.AgentSessionsTooltipWithUnread(
                    ActiveWorkCount.ToString(CultureInfo.CurrentCulture),
                    UnreadChatReplyCount.ToString(CultureInfo.CurrentCulture),
                    ActiveChatSessionCount.ToString(CultureInfo.CurrentCulture));
            }

            return Localization.StatusBar.AgentSessionsTooltipSummary(
                ActiveWorkCount.ToString(CultureInfo.CurrentCulture),
                ActiveChatSessionCount.ToString(CultureInfo.CurrentCulture));
        }
    }

    internal void OpenAgentSessionsPopup()
    {
        RefreshActiveAgentWork();
        _backgroundScope.Run(RefreshActiveChatSessionsAsync);
    }

    internal void MarkChatScopeUnread(ChatContext context)
    {
        if (ShowChat && ChatScope == context)
        {
            return;
        }

        MarkChatKeyUnread(ChatConversationKey.FromProject(context));
    }

    internal void MarkChatScopeRead(ChatContext? context)
    {
        if (context is not { } scope)
        {
            return;
        }

        MarkChatKeyRead(ChatConversationKey.FromProject(scope));
    }

    internal void MarkChatKeyUnread(in ChatConversationKey key)
    {
        if (!key.IsValid)
        {
            return;
        }

        if (ShowChat && CurrentConversationKey == key)
        {
            return;
        }

        if (_unreadChatKeys.Add(key))
        {
            NotifyUnreadChatStateChanged();
            RebuildActiveChatSessionItems();
        }

        _backgroundScope.Run(RefreshActiveChatSessionsAsync);
    }

    internal void MarkChatKeyRead(in ChatConversationKey key)
    {
        if (!key.IsValid || !_unreadChatKeys.Remove(key))
        {
            return;
        }

        NotifyUnreadChatStateChanged();
        RebuildActiveChatSessionItems();
    }

    [RelayCommand]
    private void MarkAllChatsRead()
    {
        if (_unreadChatKeys.Count == 0)
        {
            return;
        }

        _unreadChatKeys.Clear();
        NotifyUnreadChatStateChanged();
        RebuildActiveChatSessionItems();
    }

    private void NotifyUnreadChatStateChanged()
    {
        OnPropertyChanged(nameof(UnreadChatReplyCount));
        OnPropertyChanged(nameof(HasUnreadChatReplies));
        OnPropertyChanged(nameof(HasAgentSessionHighlights));
        OnPropertyChanged(nameof(AgentSessionsTooltip));
    }

    private void RefreshActiveAgentWork()
    {
        var items = new List<ActiveAgentWorkItem>();
        foreach (var prep in Browser.PreparationQueue.Items)
        {
            var issueLabel = prep.Sources.Count == 1 ? Localization.Chat.Issue : Localization.Issues.Tab;
            items.Add(new ActiveAgentWorkItem(
                AgentActivityPresentation.ShortProjectName(prep.ProjectName),
                $"{prep.Sources.Count.ToString(CultureInfo.CurrentCulture)} {issueLabel}",
                prep.IsRunning ? Localization.StatusBar.WorkRunning : Localization.StatusBar.WorkQueued,
                MaterialIconKind.FormatListChecks,
                prep.IsRunning,
                CanCancel: true,
                prep.RequestId,
                new ChatContext(Guid.Empty, prep.Project),
                OpenChat: false));
        }

        foreach (var entry in _chatStore.InFlight)
        {
            var request = entry.Value;
            items.Add(new ActiveAgentWorkItem(
                string.IsNullOrWhiteSpace(request.ScopeTitle) ? Localization.Chat.Title : request.ScopeTitle,
                request.ProjectLabel,
                Localization.StatusBar.WorkReplying,
                MaterialIconKind.ChatProcessingOutline,
                IsRunning: true,
                CanCancel: true,
                PreparationRequestId: null,
                entry.Key.Project,
                OpenChat: true,
                entry.Key.Aggregate,
                entry.Key));
        }

        if (Browser.IsValidatingTask)
        {
            var taskTitle = Browser.SelectedTask?.Task.Current.Title ?? Browser.TaskDetailReference;
            items.Add(new ActiveAgentWorkItem(
                string.IsNullOrWhiteSpace(taskTitle) ? Localization.Tasks.ValidateTask : taskTitle,
                Browser.Title,
                Localization.StatusBar.WorkValidating,
                MaterialIconKind.ClipboardCheckOutline,
                IsRunning: true,
                CanCancel: false,
                PreparationRequestId: null,
                NavigationChatContext: null,
                OpenChat: false));
        }

        foreach (var card in _chatStore.FieldSuggestions.Values.SelectMany(list => list))
        {
            if (!card.IsLoading)
            {
                continue;
            }

            items.Add(new ActiveAgentWorkItem(
                card.AffectedArea,
                AgentActivityPresentation.ShortProjectName(Browser.ChatProjectName(card.Context.Project)),
                Localization.StatusBar.WorkSuggesting,
                MaterialIconKind.Creation,
                IsRunning: true,
                CanCancel: false,
                PreparationRequestId: null,
                card.Context,
                OpenChat: true));
        }

        ActiveAgentWorkItems = items;
    }

    private async Task RefreshActiveChatSessionsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            _activeChatSessionSummaries = await _chat.ListActiveSessionsAsync(cancellationToken).ConfigureAwait(true);
            RebuildActiveChatSessionItems();
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (IOException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void RebuildActiveChatSessionItems()
    {
        var now = DateTimeOffset.Now;
        var items = new List<ActiveChatSessionItem>();
        var seen = new HashSet<ChatConversationKey>();

        foreach (var summary in _activeChatSessionSummaries)
        {
            var context = summary.Context;
            var key = ChatConversationKey.FromProject(context);
            seen.Add(key);
            var isLiveBusy = _chatStore.InFlight.ContainsKey(key);
            var hasPending = summary.PendingDecisionCount > 0;
            var hasUnread = _unreadChatKeys.Contains(key);
            var statusLabel = ResolveSessionStatusLabel(isLiveBusy, hasPending, hasUnread);
            var timestampLabel = summary.LastMessageAt != DateTimeOffset.MinValue
                ? AgentActivityPresentation.FormatTimestamp(summary.LastMessageAt, now)
                : "";
            items.Add(new ActiveChatSessionItem(
                context,
                FormatContextSessionTitle(context),
                AgentActivityPresentation.ShortProjectName(summary.ProjectName),
                statusLabel,
                timestampLabel,
                summary.LastPreview,
                IconForContext(context),
                hasPending,
                isLiveBusy,
                hasUnread));
        }

        foreach (var entry in _chatStore.InFlight)
        {
            if (!seen.Add(entry.Key))
            {
                continue;
            }

            var request = entry.Value;
            items.Add(new(
                entry.Key.Project ?? _aggregatePlaceholderContext,
                request.ScopeTitle,
                request.ProjectLabel,
                Localization.StatusBar.WorkReplying,
                AgentActivityPresentation.FormatTimestamp(request.StartedAt, now),
                request.OptimisticOwnerMessage.Text,
                request.Icon,
                HasPendingDecision: false,
                IsLiveBusy: true,
                HasUnreadReply: _unreadChatKeys.Contains(entry.Key),
                AggregateScope: entry.Key.Aggregate));
        }

        foreach (var unreadKey in _unreadChatKeys)
        {
            if (!seen.Add(unreadKey))
            {
                continue;
            }

            if (unreadKey.Project is { } projectContext)
            {
                items.Add(new ActiveChatSessionItem(
                    projectContext,
                    FormatContextSessionTitle(projectContext),
                    AgentActivityPresentation.ShortProjectName(Browser.ChatProjectName(projectContext.Project)),
                    Localization.StatusBar.ChatNewReply,
                    "",
                    "",
                    IconForContext(projectContext),
                    HasPendingDecision: false,
                    IsLiveBusy: false,
                    HasUnreadReply: true));
            }
            else if (unreadKey.Aggregate is { } aggScope)
            {
                items.Add(new(
                    _aggregatePlaceholderContext,
                    DescribeAggregateTitle(aggScope),
                    DescribeAggregateProjectLabel(aggScope),
                    Localization.StatusBar.ChatNewReply,
                    "",
                    "",
                    MaterialIconKind.ForumOutline,
                    HasPendingDecision: false,
                    IsLiveBusy: false,
                    HasUnreadReply: true,
                    AggregateScope: aggScope));
            }
        }

        ActiveChatSessions = items
            .OrderByDescending(item => item.IsLiveBusy)
            .ThenByDescending(item => item.HasUnreadReply)
            .ThenByDescending(item => item.HasPendingDecision)
            .ToArray();
    }

    private static string ResolveSessionStatusLabel(bool isLiveBusy, bool hasPending, bool hasUnread)
    {
        if (isLiveBusy)
        {
            return Localization.StatusBar.WorkReplying;
        }

        if (hasPending)
        {
            return Localization.StatusBar.ChatPendingApproval;
        }

        return hasUnread ? Localization.StatusBar.ChatNewReply : Localization.StatusBar.ChatReplied;
    }

    private static string FormatContextSessionTitle(ChatContext context)
    {
        return context switch
        {
            { IssueId: { } issue, } => $"#{issue.ToString(CultureInfo.CurrentCulture)}",
            { TaskId: { } task, } => $"&{task.ToString(CultureInfo.CurrentCulture)}",
            { PreparationId: not null, } => Localization.Chat.PreparationScope,
            { ReviewId: { } review, } => $"!{review.ToString(CultureInfo.CurrentCulture)}",
            { Tab: ChatTabKind.Tasks, } => Localization.Nav.Tasks,
            { Tab: ChatTabKind.Reviews, } => Localization.Nav.Reviews,
            { Tab: ChatTabKind.Settings, } => Localization.ProjectSettings.Tab,
            { Tab: ChatTabKind.Setup, } => Localization.Setup.Tab,
            _ => Localization.Chat.ProjectChatTitle,
        };
    }

    private void RefreshSessionsLocalization()
    {
        RefreshActiveAgentWork();
        RebuildActiveChatSessionItems();
        OnPropertyChanged(nameof(AgentSessionsTooltip));
    }

    private async Task RefreshApplicationAgentRolesAsync()
    {
        try
        {
            var settings = await Browser.WorkspaceService.ReadScopeSettingsAsync(new WorkspaceSettingsScope(null), CancellationToken.None)
                .ConfigureAwait(true);
            _applicationAssignments = settings.Effective.AgentAssignments ?? [];
            var runtimeState = _runtime.State;
            foreach (var editor in ApplicationAgentRoleEditors())
            {
                var current = settings.Overrides.AgentAssignments?.FirstOrDefault(item => item.Role == editor.Role);
                editor.Load(
                    runtimeState.AllRuntimes,
                    current,
                    null,
                    canInherit: false,
                    isControlEnabled: true,
                    allowCreditsOverage: runtimeState.Preference.AllowCreditsOverage,
                    runtime: _runtime);
            }

            RefreshUsagePresentation(runtimeState);
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (IOException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void SaveApplicationAgentRoles()
    {
        _backgroundScope.Run(_ => SaveApplicationAgentRolesAsync());
    }

    private async Task SaveApplicationAgentRolesAsync()
    {
        try
        {
            var current = await Browser.WorkspaceService.ReadScopeSettingsAsync(new WorkspaceSettingsScope(null), CancellationToken.None)
                .ConfigureAwait(true);
            var managedRoles = new HashSet<AgentRole>()
            {
                AgentRole.Chat,
                AgentRole.Prepare,
                AgentRole.Validation,
                AgentRole.Developer,
                AgentRole.Reviewer,
            };
            var updated = new List<AgentRoleAssignment>();
            if (current.Overrides.AgentAssignments is { Count: > 0, } existing)
            {
                updated.AddRange(existing.Where(item => !managedRoles.Contains(item.Role)));
            }

            foreach (var editor in ApplicationAgentRoleEditors())
            {
                if (editor.OverrideForSave is { } roleOverride)
                {
                    updated.Add(roleOverride);
                }
            }

            var normalized = updated.Count > 0 ? updated.OrderBy(item => item.Role).ToArray() : null;
            await Browser.WorkspaceService.UpdateScopeSettingsAsync(
                new WorkspaceSettingsScope(null),
                current.Overrides with { AgentAssignments = normalized, },
                CancellationToken.None).ConfigureAwait(true);
            _applicationAssignments = updated;
            await Browser.RefreshScopeSettingsAsync().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (IOException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    private AgentRoleAssignmentViewModel[] ApplicationAgentRoleEditors()
    {
        return
        [
            ApplicationChatAgentRole,
            ApplicationPrepareAgentRole,
            ApplicationValidationAgentRole,
            ApplicationDeveloperAgentRole,
            ApplicationReviewerAgentRole,
        ];
    }

    [RelayCommand]
    private async Task RefreshAgentSessionsAsync(CancellationToken cancellationToken)
    {
        RefreshActiveAgentWork();
        await RefreshActiveChatSessionsAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private void CancelAgentWorkItem(ActiveAgentWorkItem? item)
    {
        if (item is null)
        {
            return;
        }

        if (item.InFlightChatKey is { } chatKey)
        {
            CancelInFlightChat(chatKey);
            return;
        }

        if (item.PreparationRequestId is not { } prepId)
        {
            return;
        }

        Browser.CancelQueuedPreparationCommand.Execute(prepId);
    }

    [RelayCommand]
    private async Task OpenActiveChatSessionAsync(ActiveChatSessionItem? item)
    {
        if (item is null)
        {
            return;
        }

        ClearSecondaryViews();
        if (item.AggregateScope is { } aggScope)
        {
            MarkChatKeyRead(ChatConversationKey.FromAggregate(aggScope));
            if (!await Browser.NavigateToAggregateChatScopeAsync(aggScope).ConfigureAwait(true))
            {
                return;
            }

            SelectChatScopeCore(null, aggScope, true);
            ShowChat = true;
            return;
        }

        MarkChatScopeRead(item.Context);
        if (!await Browser.NavigateToChatContextAsync(item.Context).ConfigureAwait(true))
        {
            return;
        }

        SelectChatScope(Browser.ProjectChatContext is { } project
            ? item.Context with { WorkspaceId = project.WorkspaceId, }
            : item.Context);
        ShowChat = true;
        if (!item.HasPendingDecision)
        {
            return;
        }

        ShowPendingDecisions = true;
    }

    [RelayCommand]
    private async Task OpenActiveAgentWorkAsync(ActiveAgentWorkItem? item)
    {
        if (item is not { CanNavigate: true, })
        {
            return;
        }

        ClearSecondaryViews();
        if (item.NavigationAggregateScope is { } aggScope
            && await Browser.NavigateToAggregateChatScopeAsync(aggScope).ConfigureAwait(true))
        {
            MarkChatKeyRead(ChatConversationKey.FromAggregate(aggScope));
            SelectChatScopeCore(null, aggScope, true);
        }
        else if (item.NavigationChatContext is { } context
            && await Browser.NavigateToChatContextAsync(context).ConfigureAwait(true))
        {
            var resolved = Browser.ProjectChatContext is { } project
                ? context with { WorkspaceId = project.WorkspaceId, }
                : context;
            MarkChatScopeRead(resolved);
            SelectChatScope(resolved);
        }

        if (!item.OpenChat)
        {
            return;
        }

        ShowChat = true;
    }
}