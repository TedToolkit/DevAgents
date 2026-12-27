// -----------------------------------------------------------------------
// <copyright file="IAgentExecutionGateway.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Agents;

public interface IAgentExecutionGateway
{
    bool InteractiveBusy { get; }

    Task<AgentRunResult> ExecuteAsync(AgentExecutionRequest request, CancellationToken cancellationToken);

    Task ArchiveSessionAsync(
        RuntimeKind runtime, string sessionId, string workingDirectory, string? profileDirectory,
        CancellationToken cancellationToken);
}