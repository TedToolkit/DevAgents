// -----------------------------------------------------------------------
// <copyright file="DesktopChatFixture.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

namespace DevAgents.Tests;

internal sealed class DesktopChatFixture : IChatService
{
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource<ChatSnapshot>? DelayedResult { get; set; }

    public ChatDecision? Decision { get; set; }

    public InvalidDataException? ReadFailure { get; set; }

    public IReadOnlyList<ChatMessage> Messages { get; set; } = [];

    public IReadOnlyList<ActiveChatSessionSummary> ActiveSessions { get; set; } = [];

    public Task<IReadOnlyList<ActiveChatSessionSummary>> ListActiveSessionsAsync(CancellationToken cancellationToken)
    {
        return Task.FromResult(ActiveSessions);
    }

    public ChatContext? SentContext { get; private set; }

    public ChatIntent? SentIntent { get; private set; }

    public Guid? SentProposal { get; private set; }

    public int? SentRevision { get; private set; }

    public bool? Approved { get; private set; }

    public AggregateChatScope? SentDiscussionScope { get; private set; }

    private IReadOnlyList<ChatMessage> AggregateMessages { get; set; } = [];

    public Task<AggregateChatSnapshot> ReadAggregateAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        return Task.FromResult(new AggregateChatSnapshot(scope, AggregateMessages, [], false));
    }

    public Task<AggregateChatSnapshot> SendAggregateAsync(AggregateChatScope scope, string text, CancellationToken cancellationToken)
    {
        SentDiscussionScope = scope;
        AggregateMessages = [.. AggregateMessages, new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", text),];
        return ReadAggregateAsync(scope, cancellationToken);
    }

    public Task<AggregateChatSnapshot> ClearAggregateAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        AggregateMessages = [];
        return ReadAggregateAsync(scope, cancellationToken);
    }

    public Task<ChatSnapshot> ReadAsync(ChatContext context, CancellationToken cancellationToken)
    {
        if (ReadFailure is { } failure)
        {
            return Task.FromException<ChatSnapshot>(failure);
        }

        return Task.FromResult(Snapshot(context));
    }

    public Task<ChatSnapshot> ClearAsync(ChatContext context, CancellationToken cancellationToken)
    {
        Messages = [];
        return Task.FromResult(Snapshot(context));
    }

    public Task<ChatSnapshot> SendAsync(ChatContext context, string text, ChatIntent intent, Guid? proposalId, int? expectedRevision,
        CancellationToken cancellationToken)
    {
        SentContext = context;
        SentIntent = intent;
        SentProposal = proposalId;
        SentRevision = expectedRevision;
        Started.TrySetResult();
        return DelayedResult?.Task ?? Task.FromResult(Snapshot(context));
    }

    public Task<ChatSnapshot> DecideAsync(ChatContext context, Guid proposalId, int revision, bool approve,
        CancellationToken cancellationToken)
    {
        Approved = approve;
        SentContext = context;
        SentProposal = proposalId;
        SentRevision = revision;
        if (Decision is not null)
        {
            Decision = Decision with { State = approve ? ChatDecisionState.Completed : ChatDecisionState.Rejected, };
        }

        return Task.FromResult(Snapshot(context));
    }

    public Task<ChatSnapshot> RetryAsync(ChatContext context, Guid proposalId, int revision, CancellationToken cancellationToken)
    {
        return Task.FromResult(Snapshot(context));
    }

    private ChatSnapshot Snapshot(ChatContext context)
    {
        return new(context, Decision?.Context == context ? Messages : [], Decision?.Context == context ? [Decision,] : [],
            Decision?.State == ChatDecisionState.Pending ? [Decision,] : [], false);
    }
}