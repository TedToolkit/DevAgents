// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.Sessions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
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
    private IReadOnlyList<ActiveChatSessionSummary> _activeChatSessionSummaries = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveAgentWork))]
    [NotifyPropertyChangedFor(nameof(HasAnySessionPopupContent))]
    [NotifyPropertyChangedFor(nameof(ActiveWorkCount))]
    [NotifyPropertyChangedFor(nameof(AgentSessionsBadgeText))]
    [NotifyPropertyChangedFor(nameof(HasAgentSessionsBadgeText))]
    [NotifyPropertyChangedFor(nameof(AgentSessionsTooltip))]
    public partial IReadOnlyList<ActiveAgentWorkItem> ActiveAgentWorkItems { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveChatSessions))]
    [NotifyPropertyChangedFor(nameof(HasAnySessionPopupContent))]
    [NotifyPropertyChangedFor(nameof(ActiveChatSessionCount))]
    [NotifyPropertyChangedFor(nameof(HasPendingChatAttention))]
    [NotifyPropertyChangedFor(nameof(AgentSessionsBadgeText))]
    [NotifyPropertyChangedFor(nameof(HasAgentSessionsBadgeText))]
    [NotifyPropertyChangedFor(nameof(AgentSessionsTooltip))]
    public partial IReadOnlyList<ActiveChatSessionItem> ActiveChatSessions { get; set; } = [];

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

    public bool HasPendingChatAttention
    {
        get
        {
            return PendingDecisionCount > 0 || ActiveChatSessions.Any(item => item.HasPendingDecision);
        }
    }

    public string AgentSessionsBadgeText
    {
        get
        {
            if (ActiveWorkCount > 0)
            {
                return ActiveWorkCount.ToString(CultureInfo.CurrentCulture);
            }

            if (ActiveChatSessionCount > 0)
            {
                return ActiveChatSessionCount.ToString(CultureInfo.CurrentCulture);
            }

            return "";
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
            if (!HasActiveAgentWork && !HasActiveChatSessions)
            {
                return Localization.StatusBar.AgentSessionsTooltipIdle;
            }

            return Localization.StatusBar.AgentSessionsTooltipSummary(
                ActiveWorkCount.ToString(CultureInfo.CurrentCulture),
                ActiveChatSessionCount.ToString(CultureInfo.CurrentCulture));
        }
    }

    internal void OpenAgentSessionsPopup()
    {
        RefreshActiveAgentWork();
        _ = RefreshActiveChatSessionsAsync();
    }

    private void RefreshActiveAgentWork()
    {
        var items = new List<ActiveAgentWorkItem>();
        foreach (var prep in Browser.PreparationQueue.Items)
        {
            items.Add(new ActiveAgentWorkItem(
                ShortProjectName(prep.ProjectName),
                $"{prep.Sources.Count.ToString(CultureInfo.CurrentCulture)} {Localization.Issues.Tab}",
                prep.IsRunning ? Localization.StatusBar.WorkRunning : Localization.StatusBar.WorkQueued,
                MaterialIconKind.FormatListChecks,
                prep.IsRunning,
                CanCancel: true,
                prep.RequestId,
                NavigationChatContext: null,
                OpenChat: false));
        }

        if (IsSendingChat)
        {
            items.Add(new ActiveAgentWorkItem(
                string.IsNullOrWhiteSpace(ChatScopeTitle) ? Localization.Chat.Title : ChatScopeTitle,
                ChatScope is { } scope ? ShortProjectName(Browser.ChatProjectName(scope.Project)) : "",
                Localization.StatusBar.WorkReplying,
                MaterialIconKind.ChatProcessingOutline,
                IsRunning: true,
                CanCancel: false,
                PreparationRequestId: null,
                ChatScope,
                OpenChat: true));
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

        foreach (var card in _chatFieldSuggestions.Values.SelectMany(list => list))
        {
            if (!card.IsLoading)
            {
                continue;
            }

            items.Add(new ActiveAgentWorkItem(
                card.AffectedArea,
                ShortProjectName(Browser.ChatProjectName(card.Context.Project)),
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
        ActiveChatSessions = _activeChatSessionSummaries.Select(summary =>
        {
            var context = summary.Context;
            var scopeTitle = context switch
            {
                { IssueId: { } issue, } => $"#{issue.ToString(CultureInfo.CurrentCulture)}",
                { TaskId: { } task, } => $"&{task.ToString(CultureInfo.CurrentCulture)}",
                { PreparationId: not null, } => Localization.Chat.PreparationScope,
                _ => Localization.Chat.ProjectChatTitle,
            };
            var icon = context switch
            {
                { IssueId: not null, } => MaterialIconKind.AlertCircleOutline,
                { TaskId: not null, } => MaterialIconKind.ClipboardTextOutline,
                { PreparationId: not null, } => MaterialIconKind.FormatListChecks,
                _ => MaterialIconKind.FolderOutline,
            };
            var isLiveBusy = IsSendingChat && ChatScope == context;
            var hasPending = summary.PendingDecisionCount > 0;
            string statusLabel;
            if (isLiveBusy)
            {
                statusLabel = Localization.StatusBar.WorkReplying;
            }
            else if (hasPending)
            {
                statusLabel = Localization.StatusBar.ChatPendingApproval;
            }
            else
            {
                statusLabel = Localization.StatusBar.ChatReplied;
            }

            var timestampLabel = summary.LastMessageAt != DateTimeOffset.MinValue
                ? AgentActivityPresentation.FormatTimestamp(summary.LastMessageAt, now)
                : "";
            return new ActiveChatSessionItem(
                context,
                scopeTitle,
                ShortProjectName(summary.ProjectName),
                statusLabel,
                timestampLabel,
                summary.LastPreview,
                icon,
                hasPending,
                isLiveBusy);
        }).ToArray();
    }

    private void RefreshSessionsLocalization()
    {
        RefreshActiveAgentWork();
        RebuildActiveChatSessionItems();
        OnPropertyChanged(nameof(AgentSessionsTooltip));
    }

    private static string ShortProjectName(string fullName)
    {
        var slash = fullName.LastIndexOf('/', StringComparison.Ordinal);
        return slash >= 0 && slash < fullName.Length - 1 ? fullName[(slash + 1)..] : fullName;
    }

    [RelayCommand]
    private async Task RefreshAgentSessionsAsync(CancellationToken cancellationToken)
    {
        RefreshActiveAgentWork();
        await RefreshActiveChatSessionsAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task OpenActiveChatSessionAsync(ActiveChatSessionItem? item)
    {
        if (item is null)
        {
            return;
        }

        ClearSecondaryViews();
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
        if (item.NavigationChatContext is { } context
            && await Browser.NavigateToChatContextAsync(context).ConfigureAwait(true))
        {
            SelectChatScope(Browser.ProjectChatContext is { } project
                ? context with { WorkspaceId = project.WorkspaceId, }
                : context);
        }

        if (!item.OpenChat)
        {
            return;
        }

        ShowChat = true;
    }
}