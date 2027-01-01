// -----------------------------------------------------------------------
// <copyright file="AgentSessionArchiveScope.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Agents;

public sealed class AgentSessionArchiveScope(IAgentExecutionGateway gateway) : IAsyncDisposable
{
    private readonly IAgentExecutionGateway _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));

    private readonly List<AgentSessionRef> _sessions = [];

    public void Track(
        RuntimeKind? runtime,
        string? sessionId,
        string? workingDirectory,
        string? profileDirectory = null)
    {
        if (AgentSessionRef.TryCreate(runtime, sessionId, workingDirectory, profileDirectory) is not { } session)
        {
            return;
        }

        _sessions.Add(session);
    }

    public void Track(
        AgentRunResult? result,
        string? workingDirectory,
        string? profileDirectory = null)
    {
        if (AgentSessionRef.TryCreate(result, workingDirectory, profileDirectory) is not { } session)
        {
            return;
        }

        _sessions.Add(session);
    }

    public void KeepForResume(AgentSessionRef session)
    {
        _sessions.RemoveAll(item => item == session);
    }

    public ValueTask DisposeAsync()
    {
        if (_sessions.Count == 0)
        {
            return ValueTask.CompletedTask;
        }

        return new(_gateway.ArchiveSessionsAsync(_sessions, CancellationToken.None));
    }
}