// -----------------------------------------------------------------------
// <copyright file="IChatProjectStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Chat;

public interface IChatProjectStore
{
    Task<AggregateChatHistory> ReadAggregateAsync(AggregateChatScope scope, CancellationToken cancellationToken);

    Task<IAggregateChatClaim> ClaimAggregateAsync(AggregateChatScope scope, CancellationToken cancellationToken);

    string GetAggregateWorkingDirectory();

    bool HasStoredConversation(Guid projectStateId, RepositoryIdentity project, string checkout);

    Task<ChatProjectData> ReadProjectAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken, IReadOnlyDictionary<int, Guid>? legacyTaskIds = null);

    Task<IChatProjectClaim> ClaimProjectAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken, IReadOnlyDictionary<int, Guid>? legacyTaskIds = null);

    Task<ChatProjectData> ReadAsync(Guid workspaceId, RepositoryIdentity project, CancellationToken cancellationToken);

    Task<IChatProjectClaim> ClaimAsync(Guid workspaceId, RepositoryIdentity project, CancellationToken cancellationToken);

    Task<IAsyncDisposable> ClaimPublicationAsync(RepositoryIdentity project, CancellationToken cancellationToken,
        Guid? projectStateId = null, string? checkout = null);

    Task<Guid?> FindUnresolvedPublicationAsync(RepositoryIdentity project, string goalMarker, string title,
        string currentOperation, CancellationToken cancellationToken);

    Task RecordPublicationAsync(RepositoryIdentity project, PendingIssuePublication publication, CancellationToken cancellationToken);

    Task ResolvePublicationAsync(RepositoryIdentity project, string operation, CancellationToken cancellationToken);
}