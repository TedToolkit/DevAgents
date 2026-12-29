// -----------------------------------------------------------------------
// <copyright file="SampleChat.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

namespace DevAgents.Samples;

internal sealed class SampleChat : IChatService
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<object, IReadOnlyList<ChatMessage>> _history = [];

    private IReadOnlyList<ChatMessage> Read(object scope)
    {
        return _history.GetOrAdd(scope, _ => [new(Guid.NewGuid(), DateTimeOffset.UtcNow, "assistant",
            "This is a local sample workspace. Messages stay in this window."),]);
    }

    private void Append(object scope, string text)
    {
        _history[scope] = [.. Read(scope), new(Guid.NewGuid(), DateTimeOffset.UtcNow, "user", text),];
    }

    public Task<AggregateChatSnapshot> ReadAggregateAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        return Task.FromResult(new AggregateChatSnapshot(scope, Read(scope), [], false));
    }

    public Task<AggregateChatSnapshot> SendAggregateAsync(AggregateChatScope scope, string text, CancellationToken cancellationToken)
    {
        Append(scope, text);
        return ReadAggregateAsync(scope, cancellationToken);
    }

    public Task<AggregateChatSnapshot> SendAggregateModeAsync(AggregateChatScope scope, ChatModeId mode, string? text,
        CancellationToken cancellationToken, IReadOnlyList<ChatImage>? images = null)
    {
        return SendAggregateAsync(scope, text ?? "", cancellationToken);
    }

    public Task<AggregateChatSnapshot> ClearAggregateAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        _history[scope] = [];
        return ReadAggregateAsync(scope, cancellationToken);
    }

    public Task<ChatSnapshot> ReadAsync(ChatContext context, CancellationToken cancellationToken)
    {
        return Task.FromResult(new ChatSnapshot(context, Read(context), [], [], false));
    }

    public Task<ChatSnapshot> ClearAsync(ChatContext context, CancellationToken cancellationToken)
    {
        _history[context] = [];
        return ReadAsync(context, cancellationToken);
    }

    public Task<ChatSnapshot> SendAsync(ChatContext context, string text, ChatIntent intent, Guid? proposalId, int? expectedRevision,
        CancellationToken cancellationToken)
    {
        Append(context, text);
        return ReadAsync(context, cancellationToken);
    }

    public Task<ChatSnapshot> SendModeAsync(ChatContext context, ChatModeId mode, string? text, Guid? proposalId, int? expectedRevision,
        CancellationToken cancellationToken, string? targetBranch = null, IReadOnlyList<ChatImage>? images = null)
    {
        return SendAsync(context, text ?? "", ChatIntent.Discuss, proposalId, expectedRevision, cancellationToken);
    }

    public Task<ChatSnapshot> DecideAsync(ChatContext context, Guid proposalId, int revision, bool approve,
        CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task<ChatSnapshot> RetryAsync(ChatContext context, Guid proposalId, int revision, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task<IReadOnlyList<ActiveChatSessionSummary>> ListActiveSessionsAsync(CancellationToken cancellationToken)
    {
        return Task.FromResult<IReadOnlyList<ActiveChatSessionSummary>>([]);
    }
}