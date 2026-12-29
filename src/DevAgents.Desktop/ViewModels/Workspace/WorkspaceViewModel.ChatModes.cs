// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.ChatModes.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    private static readonly ChatModeDefinition _fallbackAskMode = new(
        ChatModeId.Ask,
        ChatModeInputRequirement.Required,
        ChatModeExecutionKind.AiConversational,
        IsDefault: true,
        ShowAsQuickPreset: false);

    [ObservableProperty]
    public partial IReadOnlyList<ChatModeOptionItem> AvailableChatModes { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendChat))]
    [NotifyPropertyChangedFor(nameof(SendChatDisabledReason))]
    [NotifyPropertyChangedFor(nameof(ActiveChatPromptPlaceholder))]
    [NotifyPropertyChangedFor(nameof(ShowAuditBranchSelector))]
    public partial ChatModeOptionItem? SelectedChatMode { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> AvailableAuditBranches { get; set; } = [];

    [ObservableProperty]
    public partial string? SelectedAuditBranch { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingAuditBranches { get; set; }

    public bool ShowAuditBranchSelector
    {
        get
        {
            return IsChatSessionActive && ChatScope is not null
                && SelectedChatMode?.Id is ChatModeId.AuditBranch or ChatModeId.DraftIssue;
        }
    }

    public bool HasPendingChatDecisions
    {
        get
        {
            return ChatDecisions.Any(item => item.CanDecide || item.CanRetry);
        }
    }

    private bool IsSingleModeEmptySession
    {
        get
        {
            return AvailableChatModes.Count <= 1
                && ChatMessages.Count == 0
                && !HasPendingChatDecisions
                && ActiveChatFieldSuggestions.Count == 0
                && !HasStoppedChatTurn
                && !IsRevisingProposal;
        }
    }

    public bool IsChatSessionActive
    {
        get
        {
            if (!CanUseChat)
            {
                return false;
            }

            if (ChatMessages.Count > 0 || HasPreparationQuestions || ActiveChatFieldSuggestions.Count > 0
                || IsCurrentConversationWaiting || HasStoppedChatTurn || IsRevisingProposal || HasPendingChatDecisions)
            {
                return true;
            }

            var key = CurrentConversationKey;
            return key.IsValid && _chatStore.ActiveSessions.ContainsKey(key);
        }
    }

    public bool ShowCloseChatSessionButton
    {
        get
        {
            return IsChatSessionActive && !IsSingleModeEmptySession;
        }
    }

    public bool ShowChatSessionLauncher
    {
        get
        {
            return CanUseChat && !IsChatSessionActive;
        }
    }

    public bool ShowNoChatScopeHint
    {
        get
        {
            return !CanUseChat;
        }
    }

    public bool CanCloseChatSession
    {
        get
        {
            return IsChatSessionActive && !IsChatBusy && !HasPendingChatDecisions && !IsSingleModeEmptySession;
        }
    }

    public string CloseChatSessionLabel
    {
        get
        {
            return ChatMessages.Count > 0 ? Localization.Chat.FinishSession : Localization.Chat.CloseSession;
        }
    }

    public string CloseChatSessionDisabledReason
    {
        get
        {
            if (!CanUseChat)
            {
                return Localization.Disabled.ChatNoScope;
            }

            if (IsChatBusy)
            {
                return Localization.Disabled.ChatBusy;
            }

            return HasPendingChatDecisions
                ? Localization.Disabled.ChatPendingDecisions
                : Localization.Disabled.ChatNoActiveSession;
        }
    }

    public string ActiveChatPromptPlaceholder
    {
        get
        {
            if (HasPendingChatInteraction)
            {
                return Localization.Chat.PendingInteractionPlaceholder;
            }

            return IsComposingFeedback
                ? Localization.ProjectSettings.DeliveryFeedback
                : SelectedChatMode?.Placeholder ?? Localization.Chat.PromptPlaceholder;
        }
    }

    private void NotifyChatLifecycleChanged()
    {
        OnPropertyChanged(nameof(HasPendingChatDecisions));
        OnPropertyChanged(nameof(HasPendingChatInteraction));
        OnPropertyChanged(nameof(CanTypeChatInput));
        OnPropertyChanged(nameof(IsChatSessionActive));
        OnPropertyChanged(nameof(ShowCloseChatSessionButton));
        OnPropertyChanged(nameof(ShowChatSessionLauncher));
        OnPropertyChanged(nameof(ShowNoChatScopeHint));
        OnPropertyChanged(nameof(CanCloseChatSession));
        OnPropertyChanged(nameof(CloseChatSessionLabel));
        OnPropertyChanged(nameof(CloseChatSessionDisabledReason));
        OnPropertyChanged(nameof(CanSendChat));
        OnPropertyChanged(nameof(SendChatDisabledReason));
        OnPropertyChanged(nameof(ActiveChatPromptPlaceholder));
        OnPropertyChanged(nameof(ShowAuditBranchSelector));
        RefreshProjectPlanner();
    }

    private void RefreshChatModesForCurrentScope()
    {
        var definitions = ResolveEffectiveScopeModeDefinitions();
        var key = CurrentConversationKey;
        ChatModeId? savedId = key.IsValid && _chatStore.ActiveSessions.TryGetValue(key, out var activeId)
            ? activeId
            : null;

        if (savedId is null && ChatMessages.Count > 0 && key.IsValid)
        {
            var inferred = ChatMessages.LastOrDefault(msg => msg.ModeId is not null)?.ModeId
                ?? definitions.FirstOrDefault(item => item.IsDefault)?.Id
                ?? definitions[0].Id;
            if (!definitions.Any(item => item.Id == inferred))
            {
                inferred = definitions.FirstOrDefault(item => item.IsDefault)?.Id ?? definitions[0].Id;
            }

            _chatStore.ActiveSessions[key] = inferred;
            savedId = inferred;
        }

        if (savedId is null && _chatModes is not null && definitions.Count == 1 && CanUseChat && key.IsValid)
        {
            _chatStore.ActiveSessions[key] = definitions[0].Id;
            savedId = definitions[0].Id;
        }

        var preferredId = savedId is { } id && definitions.Any(item => item.Id == id)
            ? id
            : (definitions.FirstOrDefault(item => item.IsDefault)?.Id ?? definitions[0].Id);

        var prioritizeBlockers = ChatScope?.TaskId is not null
            && Browser.SelectedTask?.Status is PreparedTaskStatus.Blocked
                or PreparedTaskStatus.Paused or PreparedTaskStatus.NeedsConfirmation;
        var options = definitions
            .OrderByDescending(item => prioritizeBlockers && item.Id == ChatModeId.ExplainBlockers)
            .ThenByDescending(item => item.ShowAsQuickPreset)
            .ThenByDescending(item => item.IsDefault)
            .Select(def => CreateModeOption(def, def.Id == preferredId))
            .ToArray();
        AvailableChatModes = options;
        SelectedChatMode = options.FirstOrDefault(item => item.IsSelected) ?? options[0];
        NotifyChatLifecycleChanged();
        if (SelectedChatMode?.Id is not (ChatModeId.AuditBranch or ChatModeId.DraftIssue) || ChatScope is not { } auditScope)
        {
            return;
        }

        _ = RefreshAuditBranchesAsync(auditScope);
    }

    partial void OnSelectedChatModeChanged(ChatModeOptionItem? value)
    {
        OnPropertyChanged(nameof(ShowAuditBranchSelector));
        if (value?.Id is not (ChatModeId.AuditBranch or ChatModeId.DraftIssue) || ChatScope is not { } scope)
        {
            return;
        }

        _ = RefreshAuditBranchesAsync(scope);
    }

    partial void OnSelectedAuditBranchChanged(string? value)
    {
        var key = CurrentConversationKey;
        if (!key.IsValid)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            _chatStore.AuditBranches.Remove(key);
            return;
        }

        _chatStore.AuditBranches[key] = value.Trim();
    }

    private async Task RefreshAuditBranchesAsync(ChatContext scope)
    {
        var key = ChatConversationKey.FromProject(scope);
        var defaultBranch = _workspace.State.Projects
            .FirstOrDefault(item => item.Registration.Identity == scope.Project)
            ?.Registration.LastKnownDefaultBranch;
        var savedBranch = key.IsValid && _chatStore.AuditBranches.TryGetValue(key, out var stored) ? stored : null;
        var messageBranch = ChatMessages
            .LastOrDefault(msg => msg.ModeId == ChatModeId.AuditBranch && msg.AuditPlan is not null)
            ?.AuditPlan?.Branch;
        var preferred = savedBranch;
        if (string.IsNullOrWhiteSpace(preferred))
        {
            preferred = !string.IsNullOrWhiteSpace(messageBranch) ? messageBranch : defaultBranch;
        }

        if (!string.IsNullOrWhiteSpace(preferred) && AvailableAuditBranches.Count == 0)
        {
            AvailableAuditBranches = [preferred,];
        }

        if (!string.IsNullOrWhiteSpace(preferred) && string.IsNullOrWhiteSpace(SelectedAuditBranch))
        {
            SelectedAuditBranch = preferred;
        }

        IsLoadingAuditBranches = true;
        try
        {
            var fetched = await _workspace.ListBranchesAsync(scope.Project, CancellationToken.None).ConfigureAwait(true);
            if (ChatScope != scope)
            {
                return;
            }

            var branches = fetched.Where(item => !string.IsNullOrWhiteSpace(item))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (!string.IsNullOrWhiteSpace(preferred) && !branches.Contains(preferred, StringComparer.Ordinal))
            {
                branches.Insert(0, preferred);
            }

            AvailableAuditBranches = branches;
            var fallbackBranch = !string.IsNullOrWhiteSpace(preferred) ? preferred : branches.FirstOrDefault();
            SelectedAuditBranch = !string.IsNullOrWhiteSpace(SelectedAuditBranch)
                && branches.Contains(SelectedAuditBranch, StringComparer.Ordinal)
                ? SelectedAuditBranch
                : fallbackBranch;
        }
        catch (Exception exception) when (IsChatFailure(exception))
        {
            if (ChatScope == scope && AvailableAuditBranches.Count == 0 && !string.IsNullOrWhiteSpace(preferred))
            {
                AvailableAuditBranches = [preferred,];
                SelectedAuditBranch = preferred;
            }
        }
        finally
        {
            if (ChatScope == scope)
            {
                IsLoadingAuditBranches = false;
            }
        }
    }

    private IReadOnlyList<ChatModeDefinition> ResolveEffectiveScopeModeDefinitions()
    {
        return FilterByLiveState(ResolveScopeModeDefinitions());
    }

    private IReadOnlyList<ChatModeDefinition> FilterByLiveState(IReadOnlyList<ChatModeDefinition> definitions)
    {
        if (ChatScope?.TaskId is not null && Browser.SelectedTask is { } selectedTask
            && selectedTask.Status is PreparedTaskStatus.Done or PreparedTaskStatus.Cancelled)
        {
            var filtered = definitions.Where(item => item.Id != ChatModeId.ReviseTask).ToArray();
            return filtered.Length > 0 ? filtered : definitions;
        }

        if (ChatScope?.PreparationId is not null && Browser.SelectedPreparation is { } selectedPreparation
            && selectedPreparation.Request.Status != PreparationStatus.NeedsInput)
        {
            var filtered = definitions.Where(item => item.Id != ChatModeId.ClarifyPreparation).ToArray();
            return filtered.Length > 0 ? filtered : definitions;
        }

        return definitions;
    }

    private IReadOnlyList<ChatModeDefinition> ResolveScopeModeDefinitions()
    {
        if (_chatModes is not null)
        {
            if (ChatScope is { } projectScope)
            {
                return _chatModes.GetModes(projectScope);
            }

            if (DiscussionScope is { } aggregateScope)
            {
                return _chatModes.GetAggregateModes(aggregateScope);
            }
        }

        return [_fallbackAskMode,];
    }

    [RelayCommand]
    private async Task StartChatSessionAsync(ChatModeId modeId, CancellationToken cancellationToken)
    {
        if (!CanUseChat || IsChatBusy)
        {
            return;
        }

        var definitions = ResolveEffectiveScopeModeDefinitions();
        if (!definitions.Any(item => item.Id == modeId))
        {
            return;
        }

        var key = CurrentConversationKey;
        if (key.IsValid)
        {
            _chatStore.ActiveSessions[key] = modeId;
        }

        RefreshChatModesForCurrentScope();
        if (HasChatImage || IsDictating || SelectedChatMode?.Id != modeId || !SelectedChatMode.AutoRunOnSelect)
        {
            return;
        }

        await SendActiveModeChatAsync(Prompt, cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task CloseChatSessionAsync(CancellationToken cancellationToken)
    {
        if (!CanCloseChatSession)
        {
            return;
        }

        var key = CurrentConversationKey;
        if (ChatMessages.Count > 0)
        {
            if (DiscussionScope is { } discussion)
            {
                await RunAggregateChatActionAsync(discussion, token => _chat.ClearAggregateAsync(discussion, token), cancellationToken)
                    .ConfigureAwait(true);
                _chatStore.AggregateCache.Remove(key);
                if (DiscussionScope != discussion)
                {
                    return;
                }
            }
            else if (ChatScope is { } scope)
            {
                if (!await RunChatActionAsync(scope, token => _chat.ClearAsync(scope, token), cancellationToken).ConfigureAwait(true)
                    || ChatScope != scope)
                {
                    return;
                }

                _chatStore.ProjectCache.Remove(key);
                _chatStore.FieldSuggestions.Remove(scope);
                PublishActiveChatFieldSuggestions();
            }
        }

        if (key.IsValid)
        {
            _chatStore.RemoveSession(key);
            _chatStore.Drafts.Remove(key);
        }

        CancelDictation();
        ClearChatImages(key);
        SelectedAuditBranch = null;
        AvailableAuditBranches = [];
        Prompt = "";
        CancelRevision();
        RefreshChatModesForCurrentScope();
        RefreshConversationPresentation();
    }

    [RelayCommand]
    private void ApplySuggestedModeSwitch(ChatModeSwitchSuggestion? suggestion)
    {
        if (suggestion is null || !CanUseChat)
        {
            return;
        }

        var definitions = ResolveEffectiveScopeModeDefinitions();
        if (!definitions.Any(item => item.Id == suggestion.TargetMode))
        {
            return;
        }

        var key = CurrentConversationKey;
        if (key.IsValid)
        {
            _chatStore.ActiveSessions[key] = suggestion.TargetMode;
        }

        RefreshChatModesForCurrentScope();
        if (string.IsNullOrWhiteSpace(suggestion.SuggestedPrompt))
        {
            return;
        }

        Prompt = suggestion.SuggestedPrompt;
    }

    private static ChatModeOptionItem CreateModeOption(ChatModeDefinition definition, bool isSelected)
    {
        return new(
            definition,
            LocalizeChatModeLabel(definition.Id),
            LocalizeChatModeDescription(definition.Id),
            LocalizeChatModePlaceholder(definition.Id),
            IconForChatMode(definition.Id),
            isSelected,
            BrushForChatMode(definition.Id));
    }

    private static string LocalizeChatModeLabel(ChatModeId mode)
    {
        return mode switch
        {
            ChatModeId.RecentDigest => Localization.Chat.ModeRecentDigest,
            ChatModeId.BacklogTriage => Localization.Chat.ModeBacklogTriage,
            ChatModeId.PlanProject => Localization.Chat.ModePlanProject,
            ChatModeId.DraftIssue => Localization.Chat.ModeDraftIssue,
            ChatModeId.AnalyzeIssueDefinition => Localization.Chat.ModeAnalyzeIssueDefinition,
            ChatModeId.FollowUpIssue => Localization.Chat.ModeFollowUpIssue,
            ChatModeId.ExplainBlockers => Localization.Chat.ModeExplainBlockers,
            ChatModeId.ReviseTask => Localization.Chat.ModeReviseTask,
            ChatModeId.ClarifyPreparation => Localization.Chat.ModeClarifyPreparation,
            ChatModeId.SummarizeFindings => Localization.Chat.ModeSummarizeFindings,
            ChatModeId.AuditSetup => Localization.Chat.ModeAuditSetup,
            ChatModeId.AuditSettings => Localization.Chat.ModeAuditSettings,
            ChatModeId.AuditBranch => Localization.Chat.ModeAuditBranch,
            _ => Localization.Chat.ModeAsk,
        };
    }

    private static string LocalizeChatModeDescription(ChatModeId mode)
    {
        return mode switch
        {
            ChatModeId.RecentDigest => Localization.Chat.ModeRecentDigestDesc,
            ChatModeId.BacklogTriage => Localization.Chat.ModeBacklogTriageDesc,
            ChatModeId.PlanProject => Localization.Chat.ModePlanProjectDesc,
            ChatModeId.DraftIssue => Localization.Chat.ModeDraftIssueDesc,
            ChatModeId.AnalyzeIssueDefinition => Localization.Chat.ModeAnalyzeIssueDefinitionDesc,
            ChatModeId.FollowUpIssue => Localization.Chat.ModeFollowUpIssueDesc,
            ChatModeId.ExplainBlockers => Localization.Chat.ModeExplainBlockersDesc,
            ChatModeId.ReviseTask => Localization.Chat.ModeReviseTaskDesc,
            ChatModeId.ClarifyPreparation => Localization.Chat.ModeClarifyPreparationDesc,
            ChatModeId.SummarizeFindings => Localization.Chat.ModeSummarizeFindingsDesc,
            ChatModeId.AuditSetup => Localization.Chat.ModeAuditSetupDesc,
            ChatModeId.AuditSettings => Localization.Chat.ModeAuditSettingsDesc,
            ChatModeId.AuditBranch => Localization.Chat.ModeAuditBranchDesc,
            _ => Localization.Chat.ModeAskDesc,
        };
    }

    private static string LocalizeChatModePlaceholder(ChatModeId mode)
    {
        return mode switch
        {
            ChatModeId.RecentDigest => Localization.Chat.ModeRecentDigestPlaceholder,
            ChatModeId.BacklogTriage => Localization.Chat.ModeBacklogTriagePlaceholder,
            ChatModeId.PlanProject => Localization.Chat.ModePlanProjectPlaceholder,
            ChatModeId.DraftIssue => Localization.Chat.ModeDraftIssuePlaceholder,
            ChatModeId.AnalyzeIssueDefinition => Localization.Chat.ModeAnalyzeIssueDefinitionPlaceholder,
            ChatModeId.FollowUpIssue => Localization.Chat.ModeFollowUpIssuePlaceholder,
            ChatModeId.ExplainBlockers => Localization.Chat.ModeExplainBlockersPlaceholder,
            ChatModeId.ReviseTask => Localization.Chat.ModeReviseTaskPlaceholder,
            ChatModeId.ClarifyPreparation => Localization.Chat.ModeClarifyPreparationPlaceholder,
            ChatModeId.SummarizeFindings => Localization.Chat.ModeSummarizeFindingsPlaceholder,
            ChatModeId.AuditSetup => Localization.Chat.ModeAuditSetupPlaceholder,
            ChatModeId.AuditSettings => Localization.Chat.ModeAuditSettingsPlaceholder,
            ChatModeId.AuditBranch => Localization.Chat.ModeAuditBranchPlaceholder,
            _ => Localization.Chat.ModeAskPlaceholder,
        };
    }

    private static MaterialIconKind IconForChatMode(ChatModeId mode)
    {
        return mode switch
        {
            ChatModeId.RecentDigest => MaterialIconKind.History,
            ChatModeId.BacklogTriage => MaterialIconKind.FormatListChecks,
            ChatModeId.PlanProject => MaterialIconKind.FolderPlus,
            ChatModeId.DraftIssue => MaterialIconKind.PlusCircleOutline,
            ChatModeId.AnalyzeIssueDefinition => MaterialIconKind.FileDocumentCheckOutline,
            ChatModeId.FollowUpIssue => MaterialIconKind.SourceBranchPlus,
            ChatModeId.ExplainBlockers => MaterialIconKind.AlertCircleOutline,
            ChatModeId.ReviseTask => MaterialIconKind.PlaylistEdit,
            ChatModeId.ClarifyPreparation => MaterialIconKind.CommentQuestionOutline,
            ChatModeId.SummarizeFindings => MaterialIconKind.MagnifyScan,
            ChatModeId.AuditSetup => MaterialIconKind.ShieldCheckOutline,
            ChatModeId.AuditSettings => MaterialIconKind.TuneVariant,
            ChatModeId.AuditBranch => MaterialIconKind.FileSearchOutline,
            _ => MaterialIconKind.MessageTextOutline,
        };
    }

    private static SolidColorBrush BrushForChatMode(ChatModeId mode)
    {
        return mode switch
        {
            ChatModeId.ExplainBlockers => Services.ThemeBrushes.IconCategoryDanger,
            ChatModeId.AuditSetup or ChatModeId.AuditSettings => Services.ThemeBrushes.IconCategoryExecution,
            ChatModeId.RecentDigest or ChatModeId.FollowUpIssue => Services.ThemeBrushes.IconCategoryGit,
            _ => Services.ThemeBrushes.IconCategoryAi,
        };
    }

    private ChatModeSwitchSuggestionItem? BuildModeSwitchSuggestionViewModel(ChatModeSwitchSuggestion? suggestion)
    {
        if (suggestion is null)
        {
            return null;
        }

        var definitions = ResolveEffectiveScopeModeDefinitions();
        if (!definitions.Any(item => item.Id == suggestion.TargetMode))
        {
            return null;
        }

        var targetLabel = LocalizeChatModeLabel(suggestion.TargetMode);
        var actionLabel = Localization.Chat.SwitchModeFormat(targetLabel);
        return new(suggestion, actionLabel, IconForChatMode(suggestion.TargetMode));
    }
}