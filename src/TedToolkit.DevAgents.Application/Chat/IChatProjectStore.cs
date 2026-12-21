// -----------------------------------------------------------------------
// <copyright file="IChatProjectStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Chat;

public interface IChatProjectStore
{
    Task<ChatProjectData> ReadAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken);

    Task<IChatProjectClaim> ClaimAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken);

    Task<IAsyncDisposable> ClaimPublicationAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken);

    Task<ChatDecision?> FindUnresolvedPublicationAsync(RepositoryIdentity project, string goalMarker, string title,
        string currentOperation, CancellationToken cancellationToken);
}