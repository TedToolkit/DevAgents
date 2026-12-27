// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.AggregateChat.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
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

        if (!ChatMessages.SequenceEqual(snapshot.Messages))
        {
            ChatMessages = snapshot.Messages;
        }

        if (!PendingDecisions.Select(item => item.Decision).SequenceEqual(snapshot.Pending))
        {
            PendingDecisions = snapshot.Pending.Select(ToDecisionItem).ToArray();
        }

        RefreshConversationPresentation();
    }

    private Task<bool> RunAggregateChatActionAsync(AggregateChatScope scope, Func<CancellationToken, Task<AggregateChatSnapshot>> action,
        in CancellationToken cancellationToken)
    {
        return scope == DiscussionScope
            ? RunChatActionCoreAsync(action, ApplyAggregateSnapshot, cancellationToken) : Task.FromResult(false);
    }

    private async Task SendAggregateChatAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        var key = ChatConversationKey.FromAggregate(scope);
        if (_chatStore.InFlight.ContainsKey(key))
        {
            return;
        }

        _chatStore.Stopped.Remove(key);

        var text = Prompt;
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var optimistic = new ChatMessage(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", text);
        var scopeTitle = DescribeAggregateTitle(scope);
        var label = DescribeAggregateProjectLabel(scope);
        _chatStore.InFlight[key] = new(cts, optimistic, DateTimeOffset.UtcNow,
            scopeTitle, label, MaterialIconKind.ForumOutline);
        Prompt = "";
        _chatStore.Drafts.Remove(key);
        SyncCurrentConversationBusyState();
        RefreshConversationPresentation();
        RefreshActiveAgentWork();
        RebuildActiveChatSessionItems();

        var completed = false;
        try
        {
            var snapshot = await _chat.SendAggregateAsync(scope, text, cts.Token).ConfigureAwait(true);
            _chatStore.AggregateCache[key] = snapshot;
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
                _chatStore.Stopped[key] = new(text, ChatIntent.Discuss, null, DateTimeOffset.UtcNow);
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
                    await RefreshAggregateChatAsync(scope, CancellationToken.None).ConfigureAwait(true);
                }
            }

            RefreshActiveAgentWork();
            RebuildActiveChatSessionItems();
        }
    }
}