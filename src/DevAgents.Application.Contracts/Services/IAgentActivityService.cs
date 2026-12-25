// -----------------------------------------------------------------------
// <copyright file="IAgentActivityService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Contracts.Services;

/// <summary>Publishes, persists, reconciles, and manages Agent activity broadcasts across Projects.</summary>
public interface IAgentActivityService
{
    event EventHandler<AgentActivityStateChangedEventArgs>? Changed;

    AgentActivityState State { get; }

    Task<AgentActivityMessage> PublishAsync(AgentActivityMessage message, CancellationToken cancellationToken);

    Task ResolveByKeyAsync(string replacementKey, AgentActivityAttention resolution, CancellationToken cancellationToken);

    Task MarkReadAsync(Guid id, CancellationToken cancellationToken);

    Task MarkAllReadAsync(CancellationToken cancellationToken);

    Task ClearCompletedAsync(CancellationToken cancellationToken);

    Task ReconcileActiveAttentionAsync(string keyPrefix, IReadOnlyCollection<string> activeReplacementKeys,
        CancellationToken cancellationToken);
}