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
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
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

    [RelayCommand]
    private async Task ClearChatAsync(CancellationToken cancellationToken)
    {
        if (!CanClearChat)
        {
            return;
        }

        if (DiscussionScope is { } discussion)
        {
            await RunAggregateChatActionAsync(discussion, token => _chat.ClearAggregateAsync(discussion, token), cancellationToken)
                .ConfigureAwait(true);
            var aggKey = ChatConversationKey.FromAggregate(discussion);
            _chatStore.Drafts.Remove(aggKey);
            _chatStore.AggregateCache.Remove(aggKey);
            _chatStore.Stopped.Remove(aggKey);
            if (DiscussionScope == discussion)
            {
                Prompt = "";
                RefreshConversationPresentation();
            }

            return;
        }

        if (ChatScope is not { } scope)
        {
            return;
        }

        if (!await RunChatActionAsync(scope, token => _chat.ClearAsync(scope, token), cancellationToken).ConfigureAwait(true)
            || ChatScope != scope)
        {
            return;
        }

        var key = ChatConversationKey.FromProject(scope);
        _chatStore.Drafts.Remove(key);
        _chatStore.ProjectCache.Remove(key);
        _chatStore.Stopped.Remove(key);
        Prompt = "";
        CancelRevision();
        _chatStore.FieldSuggestions.Remove(scope);
        PublishActiveChatFieldSuggestions();
        RefreshConversationPresentation();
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
        PrepareIssueCommand.Cancel();
        ReviseTaskCommand.Cancel();
        ClarifyPreparationCommand.Cancel();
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

        if (stopped.ModeId is { } stoppedMode)
        {
            await SendModeProjectOrAggregateAsync(Localization.Chat.ContinuePrompt, stoppedMode, cancellationToken).ConfigureAwait(true);
            return;
        }

        await SendChatTextAsync(Localization.Chat.ContinuePrompt, stopped.Intent, cancellationToken).ConfigureAwait(true);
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

        var intent = card.IsPreparationClarification ? ChatIntent.ClarifyPreparation : ChatIntent.Discuss;
        await SendChatTextAsync(answer, intent, cancellationToken).ConfigureAwait(true);
    }

#pragma warning disable RCS1231 // Generated command signatures require value parameters.
    [RelayCommand]
    private Task SendChatAsync(CancellationToken cancellationToken)
    {
        if (_revisionTarget is not null)
        {
            return SendChatIntentAsync(ChatIntent.ReviseProposal, cancellationToken);
        }

        return SendActiveModeChatAsync(Prompt, cancellationToken);
    }

    [RelayCommand]
    private Task PrepareIssueAsync(CancellationToken cancellationToken)
    {
        return SendChatIntentAsync(ChatIntent.PrepareIssue, cancellationToken);
    }

    [RelayCommand]
    private Task ReviseTaskAsync(CancellationToken cancellationToken)
    {
        return SendChatIntentAsync(ChatIntent.ReviseTask, cancellationToken);
    }

    [RelayCommand]
    private Task ClarifyPreparationAsync(CancellationToken cancellationToken)
    {
        return SendChatIntentAsync(ChatIntent.ClarifyPreparation, cancellationToken);
    }
#pragma warning restore RCS1231

    private Task SendActiveModeChatAsync(string? text, in CancellationToken cancellationToken)
    {
        if (!CanUseChat || IsChatBusy)
        {
            return Task.CompletedTask;
        }

        var mode = SelectedChatMode?.Id ?? ChatModeId.Ask;
        var definition = SelectedChatMode?.Definition;
        if (definition?.InputRequirement == ChatModeInputRequirement.Required && string.IsNullOrWhiteSpace(text))
        {
            return Task.CompletedTask;
        }

        return SendModeProjectOrAggregateAsync(text, mode, cancellationToken);
    }

    private async Task SendModeProjectOrAggregateAsync(string? text, ChatModeId mode, CancellationToken cancellationToken)
    {
        if (!CanUseChat || IsChatBusy)
        {
            return;
        }

        if (DiscussionScope is { } discussion)
        {
            await SendAggregateChatAsync(discussion, cancellationToken, mode, text).ConfigureAwait(true);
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

        _chatStore.Stopped.Remove(key);
        var displayText = string.IsNullOrWhiteSpace(text) ? LocalizeChatModeLabel(mode) : text.Trim();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var optimistic = new ChatMessage(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", displayText, ModeId: mode);
        _chatStore.InFlight[key] = new(
            cts,
            optimistic,
            DateTimeOffset.UtcNow,
            ChatScopeTitle,
            AgentActivityPresentation.ShortProjectName(Browser.ChatProjectName(scope.Project)),
            IconForContext(scope));

        if (!string.IsNullOrEmpty(Prompt) && (Prompt == text || string.IsNullOrWhiteSpace(text)))
        {
            Prompt = "";
        }

        _chatStore.Drafts.Remove(key);
        SyncCurrentConversationBusyState();
        RefreshConversationPresentation();
        RefreshActiveAgentWork();
        RebuildActiveChatSessionItems();

        var completed = false;
        try
        {
            var snapshot = await _chat.SendModeAsync(scope, mode, text, null, null, cts.Token).ConfigureAwait(true);
            _chatStore.ProjectCache[key] = snapshot;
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
                _chatStore.Stopped[key] = new(displayText, ChatIntent.Discuss, null, DateTimeOffset.UtcNow, mode);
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

                if (!string.IsNullOrWhiteSpace(text))
                {
                    RestoreUnsentPromptOnFailure(key, text);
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

    private Task SendChatIntentAsync(ChatIntent intent, in CancellationToken cancellationToken)
    {
        if (!CanSendChat)
        {
            return Task.CompletedTask;
        }

        return SendChatTextAsync(Prompt, intent, cancellationToken);
    }

    private async Task SendChatTextAsync(string text, ChatIntent intent, CancellationToken cancellationToken)
    {
        if (!CanUseChat || IsChatBusy || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (DiscussionScope is { } discussion && intent == ChatIntent.Discuss)
        {
            if (Prompt != text)
            {
                Prompt = text;
            }

            await SendAggregateChatAsync(discussion, cancellationToken).ConfigureAwait(true);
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

        _chatStore.Stopped.Remove(key);

        var proposal = _revisionTarget;
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var optimistic = new ChatMessage(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", text);
        _chatStore.InFlight[key] = new(
            cts,
            optimistic,
            DateTimeOffset.UtcNow,
            ChatScopeTitle,
            AgentActivityPresentation.ShortProjectName(Browser.ChatProjectName(scope.Project)),
            IconForContext(scope));

        if (Prompt == text)
        {
            Prompt = "";
        }

        _chatStore.Drafts.Remove(key);
        SyncCurrentConversationBusyState();
        RefreshConversationPresentation();
        RefreshActiveAgentWork();
        RebuildActiveChatSessionItems();

        var completed = false;
        try
        {
            var snapshot = await _chat.SendAsync(scope, text, intent, proposal?.Id, proposal?.Revision, cts.Token)
                .ConfigureAwait(true);
            _chatStore.ProjectCache[key] = snapshot;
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

            if (intent == ChatIntent.ClarifyPreparation)
            {
                await Browser.RefreshTaskDataAsync().ConfigureAwait(true);
            }
        }
        catch (Exception exception) when (IsChatFailure(exception))
        {
            if (cts.IsCancellationRequested)
            {
                _chatStore.Stopped[key] = new(text, intent, proposal, DateTimeOffset.UtcNow);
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

                RestoreUnsentPromptOnFailure(key, text);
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
                    await RefreshChatAsync(CancellationToken.None).ConfigureAwait(true);
                }
            }

            RefreshActiveAgentWork();
            RebuildActiveChatSessionItems();
            if (!completed)
            {
                _backgroundScope.Run(RefreshActiveChatSessionsAsync);
            }
        }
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