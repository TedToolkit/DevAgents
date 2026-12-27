// -----------------------------------------------------------------------
// <copyright file="AgentSessionRef.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Agents;

public readonly record struct AgentSessionRef(
    RuntimeKind Runtime,
    string SessionId,
    string WorkingDirectory,
    string? ProfileDirectory = null)
{
    public bool IsValid
    {
        get
        {
            return !string.IsNullOrWhiteSpace(SessionId) && !string.IsNullOrWhiteSpace(WorkingDirectory);
        }
    }

    public AgentSessionRef Normalized()
    {
        return this with { SessionId = SessionId.Trim(), };
    }

    public static AgentSessionRef? TryCreate(
        RuntimeKind? runtime,
        string? sessionId,
        string? workingDirectory,
        string? profileDirectory = null)
    {
        if (runtime is not { } kind || string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(workingDirectory))
        {
            return null;
        }

        return new AgentSessionRef(kind, sessionId.Trim(), workingDirectory, profileDirectory);
    }

    public static AgentSessionRef? TryCreate(
        AgentRunResult? result,
        string? workingDirectory,
        string? profileDirectory = null)
    {
        return TryCreate(result?.Runtime, result?.SessionId, workingDirectory, profileDirectory ?? result?.ProfileDirectory);
    }

    public static IReadOnlyList<AgentSessionRef> FromMessages(
        IEnumerable<ChatMessage> messages,
        string? workingDirectory,
        string? profileDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(messages);
        if (string.IsNullOrWhiteSpace(workingDirectory))
        {
            return [];
        }

        return messages
            .Select(message => TryCreate(
                message.Runtime, message.SessionId, workingDirectory, message.ProfileDirectory ?? profileDirectory))
            .Where(session => session is not null)
            .Select(session => session!.Value)
            .ToArray();
    }
}