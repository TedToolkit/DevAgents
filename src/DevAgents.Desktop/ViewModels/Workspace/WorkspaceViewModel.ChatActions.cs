// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.ChatActions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    private ChatConversationKey? _savingFeedback;

    private (Guid Request, Guid Id, int Offset, string Text, IReadOnlyList<ChatImage> Images)? _retryFeedback;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsComposingFeedback))]
    [NotifyPropertyChangedFor(nameof(ActiveChatPromptPlaceholder))]
    private partial Guid? FeedbackRequest { get; set; }

    public bool IsComposingFeedback
    {
        get
        {
            return FeedbackRequest is not null;
        }
    }

    [RelayCommand]
    private void ExitFeedback()
    {
        FeedbackRequest = null;
        ClearStaleFeedbackWarning();
    }

    private void ClearStaleFeedbackWarning()
    {
        if (ChatDiagnostic != Localization.ProjectSettings.OutdatedFeedback)
        {
            return;
        }

        ChatDiagnostic = "";
    }

    public bool CanAddDeliveryFeedback
    {
        get
        {
            return Browser.AwaitingDeliveryApproval && ChatScope is { TaskId: { } taskId, } scope
                && Browser.SelectedTask?.Task.Id == taskId && Browser.ProjectChatContext?.Project == scope.Project;
        }
    }

    internal bool HasFeedbackDraft
    {
        get
        {
            return HasChatImage || !string.IsNullOrWhiteSpace(Prompt);
        }
    }

    private bool CanSubmitFeedback(in Guid request)
    {
        return FeedbackRequest == request && Browser.SelectedTaskDelivery?.ApprovalRequestId == request
            && CanAddDeliveryFeedback && !Browser.IsSubmittingWorkflowNeedsInput && !IsAddingChatImages && !IsDictating;
    }

    internal bool OpenDeliveryFeedback()
    {
        if (!Browser.AwaitingDeliveryApproval || Browser.IsSubmittingWorkflowNeedsInput)
        {
            return false;
        }

        OpenTaskChat();
        if (!CanAddDeliveryFeedback || !CanTypeChatInput || IsAddingChatImages || IsDictating)
        {
            return false;
        }

        FeedbackRequest = Browser.SelectedTaskDelivery?.ApprovalRequestId;
        ClearStaleFeedbackWarning();
        if (IsChatSessionActive)
        {
            return true;
        }

        _chatStore.ActiveSessions[CurrentConversationKey] = ChatModeId.Ask;
        RefreshChatModesForCurrentScope();
        return true;
    }

    [RelayCommand]
    private async Task RequestDeliveryChangesAsync(CancellationToken cancellationToken)
    {
        if (FeedbackRequest is not { } request || !CanSubmitFeedback(request))
        {
            return;
        }

        if (Browser.FeedbackEditors.Any(item => item.IsDirty))
        {
            Browser.DecisionError = Localization.ProjectSettings.SaveFeedbackFirst;
            return;
        }

        if (HasFeedbackDraft && !await AddDeliveryFeedbackAsync(cancellationToken).ConfigureAwait(true))
        {
            return;
        }

        if (!CanSubmitFeedback(request) || HasFeedbackDraft)
        {
            return;
        }

        await Browser.DecideDeliveryCommand.ExecuteAsync("changes").ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task<bool> AddDeliveryFeedbackAsync(CancellationToken cancellationToken)
    {
        if (!CanAddDeliveryFeedback || !CanSendChat || ChatScope is not { } scope || Browser.IsSubmittingWorkflowNeedsInput
            || Browser.SelectedTaskDelivery?.ApprovalRequestId is not { } request
            || (FeedbackRequest.HasValue && FeedbackRequest != request))
        {
            return false;
        }

        var draft = Prompt;
        var delivery = Browser.SelectedTaskDelivery;
        var offset = delivery.FeedbackImages?.Count ?? 0;
        var id = Guid.NewGuid();
        var packet = ChatImagePacket.Create(draft, ChatImages, offset);
        if (_retryFeedback is { } retry && retry.Request == request && retry.Images.SequenceEqual(packet?.Originals ?? []))
        {
            // A refresh can include this note's images before the Chat journal has caught up.
            var prior = retry.Offset == offset ? packet : ChatImagePacket.Create(draft, ChatImages, retry.Offset);
            if (retry.Text == (prior?.Text ?? draft))
            {
                id = retry.Id;
                if (delivery.FeedbackIds?.Contains(id) == true)
                {
                    offset = retry.Offset;
                    packet = prior;
                }
            }
        }

        var text = packet?.Text ?? draft;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var key = ChatConversationKey.FromProject(scope);
        _retryFeedback = (request, id, offset, text, packet?.Originals ?? []);
        _savingFeedback = key;
        SyncCurrentConversationBusyState();
        Browser.IsSubmittingWorkflowNeedsInput = true;
        try
        {
            var snapshot = await _chat.AddDeliveryFeedbackAsync(scope, request, text, cancellationToken, packet?.Originals, offset, id)
                .ConfigureAwait(true);
            _retryFeedback = null;
            if (Browser.SelectedTaskDelivery?.ApprovalRequestId == request)
            {
                Browser.DecisionError = "";
                Browser.Delivery.SelectSummaryModeCommand.Execute(null);
            }

            if (packet is not null)
            {
                ClearChatImages(key);
            }

            if (_chatStore.Drafts.TryGetValue(key, out var stored) && stored == draft)
            {
                _chatStore.Drafts.Remove(key);
            }

            _chatStore.ProjectCache[key] = snapshot;
            if (CurrentConversationKey == key)
            {
                ApplyChatSnapshot(snapshot);
                ChatDiagnostic = "";
                if (Prompt == draft)
                {
                    Prompt = "";
                }
            }

            await Browser.RefreshTaskDataAsync().ConfigureAwait(true);
            return Browser.FeedbackEditors.Any(item => item.Request == request && item.Original.Id == id);
        }
        catch (Exception exception) when (IsChatFailure(exception))
        {
            if (CurrentConversationKey == key)
            {
                ChatDiagnostic = exception.Message;
            }

            return false;
        }
        finally
        {
            _savingFeedback = null;
            Browser.IsSubmittingWorkflowNeedsInput = false;
            SyncCurrentConversationBusyState();
        }
    }

    [RelayCommand]
    private void OpenProjectChat()
    {
        SelectChatScope(Browser.ProjectChatContext);
    }

    [RelayCommand]
    private void OpenIssueChat()
    {
        if (Browser.IssueChatContext is not { } context)
        {
            return;
        }

        SelectChatScope(context);
    }

    [RelayCommand]
    private void OpenTaskChat()
    {
        if (Browser.SelectedTask?.IsSample == true)
        {
            SelectChatScopeCore(null, null, false);
            return;
        }

        if (Browser.ProjectChatContext is not { } scope || Browser.SelectedTask is not { } task)
        {
            return;
        }

        SelectChatScope(scope with { TaskId = task.Task.Id, });
    }

    [RelayCommand]
    private void OpenPreparationChat()
    {
        if (Browser.SelectedPreparation?.Request.IsSample == true)
        {
            SelectChatScopeCore(null, null, false);
            return;
        }

        if (Browser.ProjectChatContext is not { } scope || Browser.SelectedPreparation is not { } preparation)
        {
            return;
        }

        SelectChatScope(scope with { PreparationId = preparation.Request.Id, });
    }

    [RelayCommand]
    private async Task OpenPendingDecisionAsync(ChatDecision decision)
    {
        ClearSecondaryViews();
        if (!await Browser.NavigateToChatContextAsync(decision.Context).ConfigureAwait(true))
        {
            return;
        }

        SelectChatScope(Browser.ProjectChatContext is { } project
            ? decision.Context with { WorkspaceId = project.WorkspaceId, } : decision.Context);
    }

    [RelayCommand]
    private void TogglePendingDecisions()
    {
        ShowPendingDecisions = !ShowPendingDecisions;
    }

    private void PublishActiveChatFieldSuggestions()
    {
        ActiveChatFieldSuggestions = ChatScope is { } scope && _chatStore.FieldSuggestions.TryGetValue(scope, out var list)
            ? list.ToArray()
            : [];
    }

    private async Task RequestTaskFieldSuggestionInChatAsync(
        TaskSelectionKey key,
        string affectedArea,
        IReadOnlyList<TaskConfirmationItem> issues)
    {
        ShowChat = true;
        OpenTaskChat();
        await Browser.FlushTaskDefinitionAutoSaveAsync(CancellationToken.None).ConfigureAwait(true);
        if (ChatScope is not { } scope || scope.TaskId != key.TaskId || _tasks is null)
        {
            return;
        }

        var card = new ChatFieldSuggestionCard(Guid.NewGuid(), scope, key, affectedArea, issues);
        if (!_chatStore.FieldSuggestions.TryGetValue(scope, out var list))
        {
            list = [];
            _chatStore.FieldSuggestions[scope] = list;
        }

        list.Insert(0, card);
        PublishActiveChatFieldSuggestions();
        RefreshActiveAgentWork();

        try
        {
            using var observer = new AgentQueueObservation(waiting => Dispatcher.UIThread.Post(() =>
            {
                card.IsQueued = waiting;
                RefreshActiveAgentWork();
            }));
            var suggestion = await _tasks.SuggestTaskFieldFixAsync(
                key.Root, key.ProjectStateId, key.Project, key.TaskId, affectedArea, CancellationToken.None)
                .ConfigureAwait(true);
            card.Explanation = suggestion.Explanation;
            card.Options = suggestion.Options
                .Select(option => new TaskFieldSuggestionOptionItem(option, FormatSuggestionOptionPreview(option), card.Id))
                .ToArray();
        }
        catch (Exception exception) when (IsChatFailure(exception) || exception is NotSupportedException)
        {
            card.ErrorMessage = exception.Message;
        }
        finally
        {
            card.IsLoading = false;
            RefreshActiveAgentWork();
        }
    }

    private static string FormatSuggestionOptionPreview(TaskFieldSuggestionOption option)
    {
        if (!string.IsNullOrWhiteSpace(option.SuggestedText))
        {
            return option.SuggestedText;
        }

        if (option.SuggestedList is { Count: > 0, } list)
        {
            return string.Join(Environment.NewLine, list.Select(item => $"- {item}"));
        }

        if (option.SuggestedCriteria is { Count: > 0, } criteria)
        {
            return string.Join(Environment.NewLine, criteria.Select(c => $"- **[{c.Kind}]** {c.Outcome} (`{c.Proof}`)"));
        }

        return "";
    }

    [RelayCommand]
    private void ApplyChatFieldSuggestionOption(TaskFieldSuggestionOptionItem? optionItem)
    {
        if (optionItem?.CardId is not { } cardId)
        {
            return;
        }

        var card = _chatStore.FieldSuggestions.Values.SelectMany(list => list).FirstOrDefault(item => item.Id == cardId);
        if (card is null)
        {
            return;
        }

        Browser.ApplyFieldSuggestionOptionToTask(card.TaskKey, card.AffectedArea, optionItem.Option);
        card.AppliedOptionLabel = optionItem.Option.Label;
    }

    [RelayCommand]
    private void DismissChatFieldSuggestion(ChatFieldSuggestionCard? card)
    {
        if (card is null || !_chatStore.FieldSuggestions.TryGetValue(card.Context, out var list))
        {
            return;
        }

        if (!list.Remove(card))
        {
            return;
        }

        PublishActiveChatFieldSuggestions();
    }

    [RelayCommand]
    private async Task RefreshChatAsync(CancellationToken cancellationToken)
    {
        _chatRefreshQueued = false;
        if (_stopping)
        {
            return;
        }

        if (DiscussionScope is { } discussion)
        {
            await RefreshAggregateChatAsync(discussion, cancellationToken).ConfigureAwait(true);
            return;
        }

        if ((ChatScope ?? Browser.WorkspaceChatContext) is not { } context)
        {
            return;
        }

        var generation = _chatGeneration;
        var readGeneration = ++_chatReadGeneration;
        try
        {
            var snapshot = await Task.Run(() => _chat.ReadAsync(context, cancellationToken), cancellationToken).ConfigureAwait(true);
            _chatStore.ProjectCache[ChatConversationKey.FromProject(snapshot.Context)] = snapshot;
            if (generation == _chatGeneration && readGeneration == _chatReadGeneration)
            {
                if (IsChatBusy)
                {
                    InteractiveBusy = snapshot.InteractiveBusy;
                }
                else
                {
                    ApplyChatSnapshot(snapshot);
                }
            }
        }
        catch (Exception exception) when (IsChatFailure(exception))
        {
            if (generation == _chatGeneration && readGeneration == _chatReadGeneration)
            {
                ChatDiagnostic = exception.Message;
            }
        }
    }

    [RelayCommand]
    private void ReviseDecision(ChatDecision decision)
    {
        if (IsChatBusy || decision.Context != ChatScope)
        {
            return;
        }

        _revisionTarget = decision;
        RevisionTargetTitle = $"{decision.Title} · r{decision.Revision.ToString(CultureInfo.CurrentCulture)}";
    }

    [RelayCommand]
    private void CancelRevision()
    {
        _revisionTarget = null;
        RevisionTargetTitle = "";
    }

    [RelayCommand]
    private void CancelInteractiveChat()
    {
        var key = CurrentConversationKey;
        if (key.IsValid && _chatStore.InFlight.TryGetValue(key, out var inFlight))
        {
            inFlight.CancellationSource.Cancel();
        }

        SendChatCommand.Cancel();
    }

    internal void CancelInFlightChat(in ChatConversationKey key)
    {
        if (!_chatStore.InFlight.TryGetValue(key, out var inFlight))
        {
            return;
        }

        inFlight.CancellationSource.Cancel();
    }

    [RelayCommand]
    private async Task ContinueChatAsync(CancellationToken cancellationToken)
    {
        if (!CanUseChat || IsChatBusy || !CurrentConversationKey.IsValid)
        {
            return;
        }

        var key = CurrentConversationKey;
        if (!_chatStore.Stopped.Remove(key, out var stopped))
        {
            return;
        }

        HasStoppedChatTurn = false;
        if (stopped.RevisionTarget is { } target)
        {
            _revisionTarget = target;
            RevisionTargetTitle = $"{target.Title} · r{target.Revision.ToString(CultureInfo.CurrentCulture)}";
        }

        var resumeMode = stopped.ModeId ?? ChatModeId.Ask;
        await SendModeProjectOrAggregateAsync(Localization.Chat.ContinuePrompt, resumeMode, cancellationToken, stopped.RevisionTarget)
            .ConfigureAwait(true);
    }

    [RelayCommand]
    private void DismissStoppedChat()
    {
        var key = CurrentConversationKey;
        if (!key.IsValid)
        {
            return;
        }

        _chatStore.Stopped.Remove(key);
        HasStoppedChatTurn = false;
    }

    [RelayCommand]
    private async Task SubmitChatQuestionsAsync(CancellationToken cancellationToken)
    {
        if (ActiveChatQuestionCard is not { CanSubmit: true, } card || !CanUseChat || IsChatBusy)
        {
            return;
        }

        var answer = card.BuildAnswerText();
        if (string.IsNullOrWhiteSpace(answer))
        {
            return;
        }

        var mode = card.IsPreparationClarification ? ChatModeId.ClarifyPreparation : (SelectedChatMode?.Id ?? ChatModeId.Ask);
        await SendModeProjectOrAggregateAsync(answer, mode, cancellationToken).ConfigureAwait(true);
    }

#pragma warning disable RCS1231 // Generated command signatures require value parameters.
    [RelayCommand]
    private Task SendChatAsync(CancellationToken cancellationToken)
    {
        if (IsDictating || IsAddingChatImages)
        {
            return Task.CompletedTask;
        }

        if (IsComposingFeedback)
        {
            return AddDeliveryFeedbackCommand.CanExecute(null)
                ? AddDeliveryFeedbackCommand.ExecuteAsync(null)
                : Task.CompletedTask;
        }

        var images = ChatImagePacket.Create(Prompt, ChatImages);
        var text = images?.Text ?? Prompt;
        if (_revisionTarget is { } proposal)
        {
            return string.IsNullOrWhiteSpace(text)
                ? Task.CompletedTask
                : SendModeProjectOrAggregateAsync(text, ResolveRevisionMode(proposal), cancellationToken, proposal, images);
        }

        return SendActiveModeChatAsync(text, cancellationToken, images);
    }
#pragma warning restore RCS1231

    private ChatModeId ResolveRevisionMode(ChatDecision target)
    {
        if (target.Kind == ChatDecisionKind.ReviseTask)
        {
            return ChatModeId.ReviseTask;
        }

        if (ChatScope is { IssueId: null, TaskId: null, PreparationId: null, ReviewId: null, })
        {
            return ChatModeId.DraftIssue;
        }

        return ChatModeId.FollowUpIssue;
    }

    private Task SendActiveModeChatAsync(string? text, in CancellationToken cancellationToken, ChatImagePacket? images = null)
    {
        if (!CanUseChat || IsChatBusy || (ShowProjectPlanner && ProjectPlanner?.Destination is null))
        {
            return Task.CompletedTask;
        }

        var mode = SelectedChatMode?.Id ?? ChatModeId.Ask;
        var definition = SelectedChatMode?.Definition;
        if (definition?.InputRequirement == ChatModeInputRequirement.Required && string.IsNullOrWhiteSpace(text))
        {
            return Task.CompletedTask;
        }

        return SendModeProjectOrAggregateAsync(text, mode, cancellationToken, images: images);
    }

    private async Task SendModeProjectOrAggregateAsync(
        string? text, ChatModeId mode, CancellationToken cancellationToken, ChatDecision? proposal = null,
        ChatImagePacket? images = null)
    {
        if (!CanUseChat || IsChatBusy)
        {
            return;
        }

        if (DiscussionScope is { } discussion)
        {
            await SendAggregateChatAsync(discussion, cancellationToken, mode, text, images).ConfigureAwait(true);
            return;
        }

        if (ChatScope is not { } scope)
        {
            return;
        }

        var key = ChatConversationKey.FromProject(scope);
        if (_chatStore.InFlight.ContainsKey(key))
        {
            return;
        }

        _chatStore.ActiveSessions[key] = mode;
        _chatStore.Stopped.Remove(key);
        var isPreset = string.IsNullOrWhiteSpace(text);
        var displayText = isPreset ? LocalizeChatModeLabel(mode) : text!.Trim();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var optimistic = new ChatMessage(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", displayText,
            ModeId: mode, IsPresetTrigger: isPreset);
        var (expectedRuntime, expectedTooltip, expectedModelDisplay) = ResolveExpectedChatRuntime(ChatMessages);
        _chatStore.InFlight[key] = new(
            cts,
            optimistic,
            DateTimeOffset.UtcNow,
            ChatScopeTitle,
            AgentActivityPresentation.ShortProjectName(Browser.ChatProjectName(scope.Project)),
            IconForContext(scope),
            expectedRuntime,
            expectedTooltip,
            expectedModelDisplay);
        _ = RefineInFlightChatRuntimeAsync(key, ResolveProjectChatSettingsScope(scope.Project));

        var draft = images?.Draft ?? text;
        if (!string.IsNullOrEmpty(Prompt) && (Prompt == draft || string.IsNullOrWhiteSpace(draft)))
        {
            Prompt = "";
        }

        _chatStore.Drafts.Remove(key);
        SyncCurrentConversationBusyState();
        RefreshConversationPresentation();
        RefreshActiveAgentWork();
        RebuildActiveChatSessionItems();

        using var queueObservation = ObserveChatQueue(key, cts);
        var completed = false;
        var targetBranch = mode is ChatModeId.AuditBranch or ChatModeId.DraftIssue
            && !string.IsNullOrWhiteSpace(SelectedAuditBranch)
            ? SelectedAuditBranch.Trim()
            : null;
        try
        {
            var snapshot = await _chat.SendModeAsync(scope, mode, text, proposal?.Id, proposal?.Revision, cts.Token,
                targetBranch, images?.Originals)
                .ConfigureAwait(true);
            _chatStore.ProjectCache[key] = snapshot;
            if (images is not null)
            {
                ClearChatImages(key);
            }

            completed = true;
            if (CurrentConversationKey == key)
            {
                ApplyChatSnapshot(snapshot);
                CancelRevision();
                ChatDiagnostic = "";
                RunStatus = Localization.Common.Idle;
            }

            if (!ShowChat || CurrentConversationKey != key)
            {
                MarkChatKeyUnread(key);
            }

            if (mode == ChatModeId.ClarifyPreparation)
            {
                await Browser.RefreshTaskDataAsync().ConfigureAwait(true);
            }
        }
        catch (Exception exception) when (IsChatFailure(exception))
        {
            if (cts.IsCancellationRequested)
            {
                _chatStore.Stopped[key] = new(displayText, ChatIntent.Discuss, proposal, DateTimeOffset.UtcNow, mode);
                if (CurrentConversationKey == key)
                {
                    ChatDiagnostic = "";
                    RunStatus = Localization.Common.Canceled;
                }
            }
            else
            {
                if (CurrentConversationKey == key)
                {
                    ChatDiagnostic = exception.Message;
                    RunStatus = Localization.Common.Failed;
                }

                if (!string.IsNullOrWhiteSpace(draft))
                {
                    RestoreUnsentPromptOnFailure(key, draft);
                }
            }
        }
        finally
        {
            _chatStore.InFlight.Remove(key);
            cts.Dispose();
            if (CurrentConversationKey == key)
            {
                SyncCurrentConversationBusyState();
                RefreshConversationPresentation();
                if (!completed && !_stopping)
                {
                    RefreshActiveAgentWork();
                }
            }

            if (completed || _stopping)
            {
                RefreshActiveAgentWork();
            }

            RebuildActiveChatSessionItems();
        }
    }

    private AgentQueueObservation ObserveChatQueue(ChatConversationKey key, CancellationTokenSource source)
    {
        return new(waiting => Dispatcher.UIThread.Post(() =>
        {
            if (!_chatStore.InFlight.TryGetValue(key, out var request) || request.CancellationSource != source)
            {
                return;
            }

            _chatStore.InFlight[key] = request with { IsQueued = waiting, };
            RefreshActiveAgentWork();
        }));
    }

    private void RestoreUnsentPromptOnFailure(in ChatConversationKey key, string text)
    {
        if (CurrentConversationKey == key)
        {
            if (string.IsNullOrWhiteSpace(Prompt))
            {
                Prompt = text;
            }

            return;
        }

        if (_chatStore.Drafts.ContainsKey(key))
        {
            return;
        }

        _chatStore.Drafts[key] = text;
    }

    private void OnActionEventExpandedChanged(in Guid messageId, bool isExpanded)
    {
        _chatStore.SetActionEventExpanded(messageId, isExpanded);
    }

    [RelayCommand]
    private async Task OpenChatActionTargetAsync(ChatActionEventViewModel? item)
    {
        if (item?.Event.TargetContext is not { } targetContext)
        {
            return;
        }

        ClearSecondaryViews();
        if (!await Browser.NavigateToChatContextAsync(targetContext).ConfigureAwait(true))
        {
            return;
        }

        SelectChatScope(Browser.ProjectChatContext is { } project
            ? targetContext with { WorkspaceId = project.WorkspaceId, }
            : targetContext);
    }

    [RelayCommand]
    private async Task OpenPublishedIssueInAppAsync(ChatDecision? decision)
    {
        if (decision?.Issue is not { Number: > 0, } issue)
        {
            return;
        }

        ClearSecondaryViews();
        await Browser.NavigateToNativeIssueNumberAsync(decision.Context.Project, issue.Number).ConfigureAwait(true);
    }

    private static MaterialIconKind IconForContext(ChatContext context)
    {
        return context switch
        {
            { IssueId: not null, } => MaterialIconKind.AlertCircleOutline,
            { TaskId: not null, } => MaterialIconKind.ClipboardTextOutline,
            { PreparationId: not null, } => MaterialIconKind.FormatListChecks,
            { ReviewId: not null, } => MaterialIconKind.SourcePull,
            { Tab: ChatTabKind.Tasks, } => MaterialIconKind.ClipboardListOutline,
            { Tab: ChatTabKind.Reviews, } => MaterialIconKind.SourcePull,
            { Tab: ChatTabKind.Settings, } => MaterialIconKind.CogOutline,
            { Tab: ChatTabKind.Setup, } => MaterialIconKind.FileTreeOutline,
            _ => MaterialIconKind.FolderOutline,
        };
    }

#pragma warning disable RCS1231 // Generated command signatures require value parameters.
    [RelayCommand]
    private Task ApproveDecisionAsync(ChatDecision decision, CancellationToken cancellationToken)
    {
        return DecideAsync(decision, true, cancellationToken);
    }

    [RelayCommand]
    private Task RejectDecisionAsync(ChatDecision decision, CancellationToken cancellationToken)
    {
        return DecideAsync(decision, false, cancellationToken);
    }
#pragma warning restore RCS1231

    private async Task DecideAsync(ChatDecision decision, bool approve, CancellationToken cancellationToken)
    {
        if (!await RunChatActionAsync(decision.Context, token => _chat.DecideAsync(decision.Context, decision.Id,
                decision.Revision, approve, token), cancellationToken).ConfigureAwait(true))
        {
            return;
        }

        CancelRevision();
        await RefreshAfterDecisionAsync(decision).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RetryDecisionAsync(ChatDecision decision, CancellationToken cancellationToken)
    {
        if (!await RunChatActionAsync(decision.Context, token => _chat.RetryAsync(decision.Context, decision.Id,
                decision.Revision, token), cancellationToken).ConfigureAwait(true))
        {
            return;
        }

        await RefreshAfterDecisionAsync(decision).ConfigureAwait(true);
    }

    private async Task RefreshAfterDecisionAsync(ChatDecision decision)
    {
        if (decision.Kind == ChatDecisionKind.ReviseTask)
        {
            await Browser.RefreshTaskDataAsync().ConfigureAwait(true);
        }
        else if (ChatDecisions.Any(item => item.Decision.Id == decision.Id && item.Decision.Revision == decision.Revision
            && item.Decision is { State: ChatDecisionState.Completed, Issue: not null, }))
        {
            await Browser.RefreshCommand.ExecuteAsync(null).ConfigureAwait(true);
        }
    }

    private Task<bool> RunChatActionAsync(ChatContext scope, Func<CancellationToken, Task<ChatSnapshot>> action,
        in CancellationToken cancellationToken)
    {
        return scope == ChatScope ? RunChatActionCoreAsync(action, ApplyChatSnapshot, cancellationToken) : Task.FromResult(false);
    }

    private async Task<bool> RunChatActionCoreAsync<T>(Func<CancellationToken, Task<T>> action, Action<T> apply,
        CancellationToken cancellationToken)
    {
        if (_stopping || IsChatBusy)
        {
            return false;
        }

        var generation = _chatGeneration;
        _chatReadGeneration++;
        IsChatBusy = true;
        _hasCustomRunStatus = true;
        RunStatus = Localization.Common.Running;
        ChatDiagnostic = "";
        try
        {
            var snapshot = await action(cancellationToken).ConfigureAwait(true);
            if (generation != _chatGeneration)
            {
                return false;
            }

            _chatReadGeneration++;
            apply(snapshot);
            RunStatus = Localization.Common.Idle;
            return true;
        }
        catch (Exception exception) when (IsChatFailure(exception))
        {
            if (generation == _chatGeneration)
            {
                ChatDiagnostic = exception.Message;
                RunStatus = cancellationToken.IsCancellationRequested ? Localization.Common.Canceled : Localization.Common.Failed;
            }

            return false;
        }
        finally
        {
            IsChatBusy = false;
            if (!_stopping)
            {
                await RefreshChatAsync(CancellationToken.None).ConfigureAwait(true);
            }
        }
    }

    private static bool IsChatFailure(Exception exception)
    {
        return exception is ArgumentException or IOException or InvalidDataException or InvalidOperationException
            or OperationCanceledException or UnauthorizedAccessException or JsonException or HttpRequestException;
    }
}