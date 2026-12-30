// -----------------------------------------------------------------------
// <copyright file="DesktopChatFixture.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

namespace DevAgents.Tests;

internal sealed class DesktopChatFixture : IChatService
{
    public bool WaitForCapacity { get; set; }

    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource<ChatSnapshot>? DelayedResult { get; set; }

    public ChatDecision? Decision { get; set; }

    public ProjectLaunchResult? ProjectResult { get; set; }

    public ProjectLaunchPlan? ProposedProject { get; set; }

    public ProjectDestination? ReviewedDestination { get; private set; }

    public Task<AggregateChatSnapshot> ReviewProjectDestinationAsync(AggregateChatScope scope, Guid messageId,
        ProjectDestination destination, CancellationToken cancellationToken)
    {
        var latest = AggregateMessages[^1];
        if (latest.Id != messageId || latest.LaunchPlan is not { } plan)
        {
            throw new InvalidOperationException("Unexpected destination review.");
        }

        ReviewedDestination = destination;
        var revised = plan with { DefaultBranch = destination.DefaultBranch, };
        AggregateMessages = [.. AggregateMessages, latest with { Id = Guid.NewGuid(), LaunchPlan = revised, },];
        return ReadAggregateAsync(scope, cancellationToken);
    }

    public Task<ProjectLaunchResult> ConfirmProjectAsync(AggregateChatScope scope, Guid messageId,
        CancellationToken cancellationToken)
    {
        if (AggregateMessages[^1].Id != messageId || ProjectResult is null)
        {
            throw new InvalidOperationException("Unexpected project confirmation.");
        }

        AggregateMessages = [];
        return Task.FromResult(ProjectResult);
    }

    public InvalidDataException? ReadFailure { get; set; }

    public IReadOnlyList<ChatMessage> Messages { get; set; } = [];

    public IReadOnlyList<ActiveChatSessionSummary> ActiveSessions { get; set; } = [];

    public Task<IReadOnlyList<ActiveChatSessionSummary>> ListActiveSessionsAsync(CancellationToken cancellationToken)
    {
        return Task.FromResult(ActiveSessions);
    }

    public ChatContext? PlaybackContext { get; set; }

    public ChatContext? SentContext { get; private set; }

    public ChatIntent? SentIntent { get; private set; }

    public ChatModeId? SentMode { get; private set; }

    public IReadOnlyList<ChatImage>? SentImages { get; private set; }

    public string? SentText { get; private set; }

    public string? SentTargetBranch { get; private set; }

    public Guid? SentProposal { get; private set; }

    public int? SentRevision { get; private set; }

    public bool? Approved { get; private set; }

    public AggregateChatScope? SentDiscussionScope { get; private set; }

    public ChatModeId? SentAggregateMode { get; private set; }

    private IReadOnlyList<ChatMessage> AggregateMessages { get; set; } = [];

    public Task<AggregateChatSnapshot> ReadAggregateAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        return Task.FromResult(new AggregateChatSnapshot(scope, AggregateMessages, [], false));
    }

    public Task<AggregateChatSnapshot> SendAggregateAsync(AggregateChatScope scope, string text, CancellationToken cancellationToken)
    {
        return SendAggregateModeAsync(scope, ChatModeId.Ask, text, cancellationToken);
    }

    public IReadOnlyList<string> ProjectGroups { get; set; } = [];

    public Task<IReadOnlyList<string>> ListProjectGroupsAsync(Guid connectionId, CancellationToken cancellationToken)
    {
        return Task.FromResult(ProjectGroups);
    }

    public ProjectLocations Locations { get; set; } = new([], []);

    public Task<ProjectLocations> GetProjectLocationsAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        return Task.FromResult(Locations);
    }

    public ProjectDestination? SentDestination { get; private set; }

    public Task<AggregateChatSnapshot> PlanProjectAsync(AggregateChatScope scope, ProjectDestination destination, string text,
        CancellationToken cancellationToken)
    {
        SentDestination = destination;
        return SendAggregateModeAsync(scope, ChatModeId.PlanProject, text, cancellationToken);
    }

    public Task<AggregateChatSnapshot> SendAggregateModeAsync(AggregateChatScope scope, ChatModeId mode, string? text,
        CancellationToken cancellationToken, IReadOnlyList<ChatImage>? images = null)
    {
        SentDiscussionScope = scope;
        SentAggregateMode = mode;
        SentImages = images;
        SentText = text;
        var display = string.IsNullOrWhiteSpace(text) ? mode.ToString() : text;
        AggregateMessages = [.. AggregateMessages, new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", display, ModeId: mode),];
        if (mode == ChatModeId.PlanProject && ProposedProject is not null)
        {
            var plan = new ChatMessage(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", "Review", ModeId: mode,
                LaunchPlan: ProposedProject);
            AggregateMessages = [.. AggregateMessages, plan,];
        }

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
        SentText = text;
        SentProposal = proposalId;
        SentRevision = expectedRevision;
        Started.TrySetResult();
        return DelayedResult?.Task ?? Task.FromResult(Snapshot(context));
    }

    public Guid? FeedbackRequest { get; private set; }

    public Guid? FeedbackId { get; private set; }

    public Task<ChatSnapshot> AddDeliveryFeedbackAsync(
        ChatContext context, Guid requestId, string text, CancellationToken cancellationToken,
        IReadOnlyList<ChatImage>? images = null, int imageOffset = 0, Guid? feedbackId = null)
    {
        SentContext = context;
        FeedbackRequest = requestId;
        FeedbackId = feedbackId;
        SentImages = images;
        SentText = text;
        return DelayedResult?.Task ?? Task.FromResult(Snapshot(context));
    }

    public Task<ChatSnapshot> SendModeAsync(ChatContext context, ChatModeId mode, string? text, Guid? proposalId,
        int? expectedRevision, CancellationToken cancellationToken, string? targetBranch = null, IReadOnlyList<ChatImage>? images = null)
    {
        SentContext = context;
        SentMode = mode;
        SentImages = images;
        SentTargetBranch = targetBranch;
        SentIntent = proposalId is not null
            ? ChatIntent.ReviseProposal
            : mode switch
            {
                ChatModeId.DraftIssue or ChatModeId.FollowUpIssue => ChatIntent.PrepareIssue,
                ChatModeId.ReviseTask => ChatIntent.ReviseTask,
                ChatModeId.ClarifyPreparation => ChatIntent.ClarifyPreparation,
                ChatModeId.AnalyzeIssueDefinition => ChatIntent.AnalyzeIssueDefinition,
                _ => ChatIntent.Discuss,
            };
        SentText = text;
        SentProposal = proposalId;
        SentRevision = expectedRevision;
        var display = string.IsNullOrWhiteSpace(text) ? mode.ToString() : text;
        Messages = [.. Messages, new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", display, ModeId: mode),];
        if (WaitForCapacity)
        {
            AgentQueueObservation.Report(true);
        }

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
        return new(context, Decision?.Context == context || PlaybackContext == context ? Messages : [],
            Decision?.Context == context ? [Decision,] : [],
            Decision?.State == ChatDecisionState.Pending ? [Decision,] : [], false);
    }
}