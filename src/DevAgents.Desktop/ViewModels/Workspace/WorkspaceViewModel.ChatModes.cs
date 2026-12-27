// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.ChatModes.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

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
        ShowAsQuickPreset: false,
        IconKey: "MessageTextOutline",
        SlashCommand: "/ask",
        ContextRecipeSummary: "Read-only Q&A",
        PreferredRole: AgentRole.Chat);

    [ObservableProperty]
    public partial IReadOnlyList<ChatModeOptionItem> AvailableChatModes { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQuickPresetChatModes))]
    public partial IReadOnlyList<ChatModeOptionItem> QuickPresetChatModes { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendChat))]
    [NotifyPropertyChangedFor(nameof(SendChatDisabledReason))]
    [NotifyPropertyChangedFor(nameof(ActiveChatPromptPlaceholder))]
    public partial ChatModeOptionItem? SelectedChatMode { get; set; }

    [ObservableProperty]
    public partial bool IsSlashModePickerOpen { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<ChatModeOptionItem> SlashModeSuggestions { get; set; } = [];

    public bool HasQuickPresetChatModes
    {
        get
        {
            return QuickPresetChatModes.Count > 0;
        }
    }

    public string ActiveChatPromptPlaceholder
    {
        get
        {
            return SelectedChatMode?.Placeholder ?? Localization.Chat.PromptPlaceholder;
        }
    }

    partial void OnPromptChanged(string value)
    {
        UpdateSlashModePicker(value);
    }

    private void RefreshChatModesForCurrentScope()
    {
        var definitions = ResolveScopeModeDefinitions();
        var key = CurrentConversationKey;
        var preferredId = key.IsValid && _chatStore.SelectedModes.TryGetValue(key, out var savedId)
            ? savedId
            : (definitions.FirstOrDefault(item => item.IsDefault)?.Id ?? definitions[0].Id);

        if (!definitions.Any(item => item.Id == preferredId))
        {
            preferredId = definitions.FirstOrDefault(item => item.IsDefault)?.Id ?? definitions[0].Id;
        }

        var options = definitions.Select(def => CreateModeOption(def, def.Id == preferredId)).ToArray();
        AvailableChatModes = options;
        QuickPresetChatModes = options.Where(item => item.Definition.ShowAsQuickPreset).ToArray();
        SelectedChatMode = options.FirstOrDefault(item => item.IsSelected) ?? options[0];
        UpdateSlashModePicker(Prompt);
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

    private void UpdateSlashModePicker(string value)
    {
        if (!CanUseChat || string.IsNullOrEmpty(value) || value[0] != '/'
            || value.Contains('\n', StringComparison.Ordinal) || value.Contains('\r', StringComparison.Ordinal))
        {
            IsSlashModePickerOpen = false;
            SlashModeSuggestions = [];
            return;
        }

        var query = value.Trim();
        var matches = AvailableChatModes
            .Where(item => query.Length == 1
                || item.SlashCommand.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Label.Contains(query[1..], StringComparison.OrdinalIgnoreCase))
            .ToArray();
        SlashModeSuggestions = matches;
        IsSlashModePickerOpen = matches.Length > 0;
    }

    [RelayCommand]
    private void SelectChatMode(ChatModeId modeId)
    {
        var definitions = ResolveScopeModeDefinitions();
        if (!definitions.Any(item => item.Id == modeId))
        {
            return;
        }

        if (CurrentConversationKey.IsValid)
        {
            _chatStore.SelectedModes[CurrentConversationKey] = modeId;
        }

        if (Prompt.StartsWith('/', StringComparison.Ordinal))
        {
            Prompt = "";
        }

        IsSlashModePickerOpen = false;
        RefreshChatModesForCurrentScope();
    }

    [RelayCommand]
    private async Task RunQuickPresetAsync(ChatModeId modeId, CancellationToken cancellationToken)
    {
        if (!CanUseChat || IsChatBusy)
        {
            return;
        }

        SelectChatMode(modeId);
        if (SelectedChatMode?.Id != modeId || !SelectedChatMode.IsZeroTyping)
        {
            return;
        }

        await SendActiveModeChatAsync(Prompt, cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private void ApplySuggestedModeSwitch(ChatModeSwitchSuggestion? suggestion)
    {
        if (suggestion is null)
        {
            return;
        }

        var definitions = ResolveScopeModeDefinitions();
        if (!definitions.Any(item => item.Id == suggestion.TargetMode))
        {
            return;
        }

        SelectChatMode(suggestion.TargetMode);
        if (string.IsNullOrWhiteSpace(suggestion.SuggestedPrompt))
        {
            return;
        }

        Prompt = suggestion.SuggestedPrompt;
    }

    [RelayCommand]
    private void DismissSlashModePicker()
    {
        IsSlashModePickerOpen = false;
    }

    private static ChatModeOptionItem CreateModeOption(ChatModeDefinition definition, bool isSelected)
    {
        return new(
            definition,
            LocalizeChatModeLabel(definition.Id),
            LocalizeChatModeDescription(definition.Id),
            LocalizeChatModePlaceholder(definition.Id),
            IconForChatMode(definition.Id),
            isSelected);
    }

    private static string LocalizeChatModeLabel(ChatModeId mode)
    {
        return mode switch
        {
            ChatModeId.RecentDigest => Localization.Chat.ModeRecentDigest,
            ChatModeId.BacklogTriage => Localization.Chat.ModeBacklogTriage,
            ChatModeId.DraftIssue => Localization.Chat.ModeDraftIssue,
            ChatModeId.AnalyzeIssueDefinition => Localization.Chat.ModeAnalyzeIssueDefinition,
            ChatModeId.FollowUpIssue => Localization.Chat.ModeFollowUpIssue,
            ChatModeId.ExplainBlockers => Localization.Chat.ModeExplainBlockers,
            ChatModeId.ReviseTask => Localization.Chat.ModeReviseTask,
            ChatModeId.ClarifyPreparation => Localization.Chat.ModeClarifyPreparation,
            ChatModeId.SummarizeFindings => Localization.Chat.ModeSummarizeFindings,
            ChatModeId.AuditSetup => Localization.Chat.ModeAuditSetup,
            _ => Localization.Chat.ModeAsk,
        };
    }

    private static string LocalizeChatModeDescription(ChatModeId mode)
    {
        return mode switch
        {
            ChatModeId.RecentDigest => Localization.Chat.ModeRecentDigestDesc,
            ChatModeId.BacklogTriage => Localization.Chat.ModeBacklogTriageDesc,
            ChatModeId.DraftIssue => Localization.Chat.ModeDraftIssueDesc,
            ChatModeId.AnalyzeIssueDefinition => Localization.Chat.ModeAnalyzeIssueDefinitionDesc,
            ChatModeId.FollowUpIssue => Localization.Chat.ModeFollowUpIssueDesc,
            ChatModeId.ExplainBlockers => Localization.Chat.ModeExplainBlockersDesc,
            ChatModeId.ReviseTask => Localization.Chat.ModeReviseTaskDesc,
            ChatModeId.ClarifyPreparation => Localization.Chat.ModeClarifyPreparationDesc,
            ChatModeId.SummarizeFindings => Localization.Chat.ModeSummarizeFindingsDesc,
            ChatModeId.AuditSetup => Localization.Chat.ModeAuditSetupDesc,
            _ => Localization.Chat.ModeAskDesc,
        };
    }

    private static string LocalizeChatModePlaceholder(ChatModeId mode)
    {
        return mode switch
        {
            ChatModeId.RecentDigest => Localization.Chat.ModeRecentDigestPlaceholder,
            ChatModeId.BacklogTriage => Localization.Chat.ModeBacklogTriagePlaceholder,
            ChatModeId.DraftIssue => Localization.Chat.ModeDraftIssuePlaceholder,
            ChatModeId.AnalyzeIssueDefinition => Localization.Chat.ModeAnalyzeIssueDefinitionPlaceholder,
            ChatModeId.FollowUpIssue => Localization.Chat.ModeFollowUpIssuePlaceholder,
            ChatModeId.ExplainBlockers => Localization.Chat.ModeExplainBlockersPlaceholder,
            ChatModeId.ReviseTask => Localization.Chat.ModeReviseTaskPlaceholder,
            ChatModeId.ClarifyPreparation => Localization.Chat.ModeClarifyPreparationPlaceholder,
            ChatModeId.SummarizeFindings => Localization.Chat.ModeSummarizeFindingsPlaceholder,
            ChatModeId.AuditSetup => Localization.Chat.ModeAuditSetupPlaceholder,
            _ => Localization.Chat.ModeAskPlaceholder,
        };
    }

    private static MaterialIconKind IconForChatMode(ChatModeId mode)
    {
        return mode switch
        {
            ChatModeId.RecentDigest => MaterialIconKind.History,
            ChatModeId.BacklogTriage => MaterialIconKind.FormatListChecks,
            ChatModeId.DraftIssue => MaterialIconKind.PlusCircleOutline,
            ChatModeId.AnalyzeIssueDefinition => MaterialIconKind.FileDocumentCheckOutline,
            ChatModeId.FollowUpIssue => MaterialIconKind.SourceBranchPlus,
            ChatModeId.ExplainBlockers => MaterialIconKind.AlertCircleOutline,
            ChatModeId.ReviseTask => MaterialIconKind.PlaylistEdit,
            ChatModeId.ClarifyPreparation => MaterialIconKind.CommentQuestionOutline,
            ChatModeId.SummarizeFindings => MaterialIconKind.MagnifyScan,
            ChatModeId.AuditSetup => MaterialIconKind.ShieldCheckOutline,
            _ => MaterialIconKind.MessageTextOutline,
        };
    }

    private ChatModeSwitchSuggestionItem? BuildModeSwitchSuggestionViewModel(ChatModeSwitchSuggestion? suggestion)
    {
        if (suggestion is null)
        {
            return null;
        }

        var definitions = ResolveScopeModeDefinitions();
        if (!definitions.Any(item => item.Id == suggestion.TargetMode))
        {
            return null;
        }

        var targetLabel = LocalizeChatModeLabel(suggestion.TargetMode);
        var actionLabel = Localization.Chat.SwitchModeFormat(targetLabel);
        return new(suggestion, actionLabel, IconForChatMode(suggestion.TargetMode));
    }
}