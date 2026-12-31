// -----------------------------------------------------------------------
// <copyright file="IChatService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Contracts.Services;

public interface IChatService
{
#pragma warning disable RCS1231 // Asynchronous implementations cannot use in parameters.
    Task<IReadOnlyList<string>> ListProjectGroupsAsync(Guid connectionId, CancellationToken cancellationToken)
    {
        return Task.FromResult<IReadOnlyList<string>>([]);
    }

    Task<ProjectLocations> GetProjectLocationsAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        return Task.FromResult(new ProjectLocations([], []));
    }

    Task<AggregateChatSnapshot> ReviewProjectDestinationAsync(AggregateChatScope scope, Guid messageId,
        ProjectDestination destination, CancellationToken cancellationToken)
    {
        throw new NotSupportedException("Project review is unavailable.");
    }

    Task<AggregateChatSnapshot> PlanProjectAsync(AggregateChatScope scope, ProjectDestination destination, string text,
        CancellationToken cancellationToken)
    {
        throw new NotSupportedException("Project planning is unavailable.");
    }

    Task<ProjectLaunchResult> ConfirmProjectAsync(AggregateChatScope scope, Guid messageId, CancellationToken cancellationToken)
    {
        throw new NotSupportedException("Project creation is unavailable.");
    }
#pragma warning restore RCS1231

    Task<AggregateChatSnapshot> ReadAggregateAsync(AggregateChatScope scope, CancellationToken cancellationToken);

    Task<AggregateChatSnapshot> SendAggregateAsync(AggregateChatScope scope, string text, CancellationToken cancellationToken);

    Task<AggregateChatSnapshot> SendAggregateModeAsync(AggregateChatScope scope, ChatModeId mode, string? text,
        CancellationToken cancellationToken, IReadOnlyList<ChatImage>? images = null);

#pragma warning disable RCS1231 // Implementations may await the turn.
    /// <summary>Reports transient, cumulative reply text. Only the returned snapshot is authoritative.</summary>
    Task<AggregateChatSnapshot> StreamAggregateAsync(AggregateChatScope scope, ChatModeId mode, string? text,
        IProgress<string>? preview, CancellationToken cancellationToken, IReadOnlyList<ChatImage>? images = null)
    {
        return SendAggregateModeAsync(scope, mode, text, cancellationToken, images);
    }

    /// <summary>Reports transient, cumulative reply text for runtimes with incremental output.</summary>
    Task<ChatSnapshot> StreamAsync(ChatContext context, ChatModeId mode, string? text, Guid? proposalId, int? expectedRevision,
        IProgress<string>? preview, CancellationToken cancellationToken, string? targetBranch = null,
        IReadOnlyList<ChatImage>? images = null)
    {
        return SendModeAsync(context, mode, text, proposalId, expectedRevision, cancellationToken, targetBranch, images);
    }
#pragma warning restore RCS1231

    Task<AggregateChatSnapshot> ClearAggregateAsync(AggregateChatScope scope, CancellationToken cancellationToken);

    Task<ChatSnapshot> ReadAsync(ChatContext context, CancellationToken cancellationToken);

    Task<ChatSnapshot> ClearAsync(ChatContext context, CancellationToken cancellationToken);

    Task<ChatSnapshot> SendAsync(ChatContext context, string text, ChatIntent intent, Guid? proposalId, int? expectedRevision,
        CancellationToken cancellationToken);

#pragma warning disable RCS1231 // Async methods cannot take in parameters.
    Task<ChatSnapshot> AddDeliveryFeedbackAsync(
        ChatContext context, Guid requestId, string text, CancellationToken cancellationToken,
        IReadOnlyList<ChatImage>? images = null, int imageOffset = 0, Guid? feedbackId = null)
#pragma warning restore RCS1231
    {
        return Task.FromException<ChatSnapshot>(new NotSupportedException("Delivery feedback is unavailable."));
    }

    Task<ChatSnapshot> SendModeAsync(ChatContext context, ChatModeId mode, string? text, Guid? proposalId, int? expectedRevision,
        CancellationToken cancellationToken, string? targetBranch = null, IReadOnlyList<ChatImage>? images = null);

    Task<ChatSnapshot> DecideAsync(ChatContext context, Guid proposalId, int revision, bool approve, CancellationToken cancellationToken);

    Task<ChatSnapshot> RetryAsync(ChatContext context, Guid proposalId, int revision, CancellationToken cancellationToken);

    Task<IReadOnlyList<ActiveChatSessionSummary>> ListActiveSessionsAsync(CancellationToken cancellationToken);
}