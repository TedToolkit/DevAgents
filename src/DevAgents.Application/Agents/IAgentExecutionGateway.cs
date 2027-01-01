// -----------------------------------------------------------------------
// <copyright file="IAgentExecutionGateway.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Agents;

public interface IAgentExecutionGateway
{
    bool InteractiveBusy { get; }

    (RuntimeKind? Runtime, string? ModelId, string? ReasoningEffort) PreviewExecutor(AgentRoleAssignment? assignment)
    {
        return (assignment?.Runtime, assignment?.ModelId, assignment?.ReasoningEffort);
    }

    Task<AgentRunResult> ExecuteAsync(AgentExecutionRequest request, CancellationToken cancellationToken);

    Task ArchiveSessionAsync(
        RuntimeKind runtime, string sessionId, string workingDirectory, string? profileDirectory,
        CancellationToken cancellationToken);

#pragma warning disable RCS1231
    Task<bool> IsSessionArchivedAsync(
        RuntimeKind runtime, string sessionId, string workingDirectory, string? profileDirectory,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(false);
    }
#pragma warning restore RCS1231
}