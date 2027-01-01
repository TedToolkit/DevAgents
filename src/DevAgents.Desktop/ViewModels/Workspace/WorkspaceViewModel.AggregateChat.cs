// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.AggregateChat.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    private async Task RefreshAggregateChatAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        var generation = _chatGeneration;
        var readGeneration = ++_chatReadGeneration;
        try
        {
            var snapshot = await Task.Run(() => _chat.ReadAggregateAsync(scope, cancellationToken), cancellationToken)
                .ConfigureAwait(true);
            _chatStore.AggregateCache[ChatConversationKey.FromAggregate(scope)] = snapshot;
            if (generation != _chatGeneration || readGeneration != _chatReadGeneration)
            {
                return;
            }

            if (IsChatBusy)
            {
                InteractiveBusy = snapshot.InteractiveBusy;
            }
            else
            {
                ApplyAggregateSnapshot(snapshot);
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

    private void ApplyAggregateSnapshot(AggregateChatSnapshot snapshot)
    {
        InteractiveBusy = snapshot.InteractiveBusy;
        _chatStore.AggregateCache[ChatConversationKey.FromAggregate(snapshot.Scope)] = snapshot;
        if (DiscussionScope != snapshot.Scope)
        {
            return;
        }

        var hadMessages = ChatMessages.Count > 0;
        if (!ChatMessages.SequenceEqual(snapshot.Messages))
        {
            ChatMessages = snapshot.Messages;
        }

        if (!PendingDecisions.Select(item => item.Decision).SequenceEqual(snapshot.Pending))
        {
            PendingDecisions = snapshot.Pending.Select(ToDecisionItem).ToArray();
        }

        if (hadMessages && ChatMessages.Count == 0 && !HasPendingChatDecisions && CurrentConversationKey.IsValid)
        {
            _chatStore.RemoveSession(CurrentConversationKey);
            SelectedAuditBranch = null;
            AvailableAuditBranches = [];
            RefreshChatModesForCurrentScope();
        }
        else if (ChatMessages.Count > 0 && CurrentConversationKey.IsValid
            && !_chatStore.ActiveSessions.ContainsKey(CurrentConversationKey))
        {
            RefreshChatModesForCurrentScope();
        }

        RefreshConversationPresentation();
    }

    private Task<bool> RunAggregateChatActionAsync(AggregateChatScope scope, Func<CancellationToken, Task<AggregateChatSnapshot>> action,
        in CancellationToken cancellationToken)
    {
        return scope == DiscussionScope
            ? RunChatActionCoreAsync(action, ApplyAggregateSnapshot, cancellationToken) : Task.FromResult(false);
    }

    private async Task SendAggregateChatAsync(AggregateChatScope scope, CancellationToken cancellationToken,
        ChatModeId? modeOverride = null, string? textOverride = null, ChatImagePacket? images = null)
    {
        var key = ChatConversationKey.FromAggregate(scope);
        if (_chatStore.InFlight.ContainsKey(key))
        {
            return;
        }

        var mode = modeOverride ?? SelectedChatMode?.Id ?? ChatModeId.Ask;
        var destination = mode == ChatModeId.PlanProject ? ProjectPlanner?.Destination : null;
        if (mode == ChatModeId.PlanProject && destination is null)
        {
            ChatDiagnostic = ProjectPlanner?.Hint ?? Localization.Chat.ProjectChooseLocation;
            return;
        }

        _chatStore.ActiveSessions[key] = mode;
        _chatStore.Stopped.Remove(key);
        var rawText = textOverride ?? Prompt;
        var isPreset = string.IsNullOrWhiteSpace(rawText);
        var displayText = isPreset ? LocalizeChatModeLabel(mode) : rawText!.Trim();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var optimistic = new ChatMessage(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", displayText,
            ModeId: mode, IsPresetTrigger: isPreset);
        var scopeTitle = DescribeAggregateTitle(scope);
        var label = DescribeAggregateProjectLabel(scope);
        var (expectedRuntime, expectedTooltip, expectedModelDisplay) = ResolveExpectedChatRuntime(ChatMessages);
        _chatStore.InFlight[key] = new(cts, optimistic, DateTimeOffset.UtcNow,
            scopeTitle, label, MaterialIconKind.ForumOutline, expectedRuntime, expectedTooltip, expectedModelDisplay);
        _ = RefineInFlightChatRuntimeAsync(
            key,
            new WorkspaceSettingsScope(
                scope.WorkspacePath,
                Provider: scope.Provider,
                Server: scope.Server,
                NamespacePath: scope.GroupPath));
        var draft = images?.Draft ?? rawText;
        if (textOverride is null || Prompt == draft)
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
        try
        {
            // Route attachments through mode validation so an unsupported plan keeps its draft and images.
            var snapshot = destination is null || images is not null
                ? await _chat.SendAggregateModeAsync(scope, mode, rawText, cts.Token, images?.Originals).ConfigureAwait(true)
                : await _chat.PlanProjectAsync(scope, destination, rawText!, cts.Token).ConfigureAwait(true);
            _chatStore.AggregateCache[key] = snapshot;
            if (images is not null)
            {
                ClearChatImages(key);
            }

            completed = true;
            if (CurrentConversationKey == key)
            {
                ApplyAggregateSnapshot(snapshot);
                ChatDiagnostic = "";
                RunStatus = Localization.Common.Idle;
            }

            if (!ShowChat || CurrentConversationKey != key)
            {
                MarkChatKeyUnread(key);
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
                    await RefreshAggregateChatAsync(scope, CancellationToken.None).ConfigureAwait(true);
                }
            }

            RefreshActiveAgentWork();
            RebuildActiveChatSessionItems();
        }
    }
}