// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.AggregateChat.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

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
        if (DiscussionScope != snapshot.Scope)
        {
            return;
        }

        if (!ChatMessages.SequenceEqual(snapshot.Messages))
        {
            ChatMessages = snapshot.Messages;
        }

        if (PendingDecisions.Select(item => item.Decision).SequenceEqual(snapshot.Pending))
        {
            return;
        }

        PendingDecisions = snapshot.Pending.Select(ToDecisionItem).ToArray();
    }

    private Task<bool> RunAggregateChatActionAsync(AggregateChatScope scope, Func<CancellationToken, Task<AggregateChatSnapshot>> action,
        in CancellationToken cancellationToken)
    {
        return scope == DiscussionScope
            ? RunChatActionCoreAsync(action, ApplyAggregateSnapshot, cancellationToken) : Task.FromResult(false);
    }

    private async Task SendAggregateChatAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        var text = Prompt;
        IsSendingChat = true;
        try
        {
            if (await RunAggregateChatActionAsync(scope, token => _chat.SendAggregateAsync(scope, text, token), cancellationToken)
                    .ConfigureAwait(true) && DiscussionScope == scope)
            {
                Prompt = "";
            }
        }
        finally
        {
            IsSendingChat = false;
        }
    }
}