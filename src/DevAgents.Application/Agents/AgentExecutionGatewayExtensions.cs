// -----------------------------------------------------------------------
// <copyright file="AgentExecutionGatewayExtensions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Diagnostics;

namespace DevAgents.Application.Agents;

public static class AgentExecutionGatewayExtensions
{
#pragma warning disable RCS1231 // Delegates directly to async gateway without breaking optional named parameters.
    public static Task<AgentRunResult> AnalyzeAsync(
        this IAgentExecutionGateway gateway,
        string workingDirectory,
        string prompt,
        IProgress<AgentRunEvent>? progress,
        JsonElement? outputSchema,
        string? credentialVariable,
        CancellationToken cancellationToken,
        bool usesInteractiveSlot = true,
        AgentRoleAssignment? roleAssignment = null,
        AgentExecutionPriority? priority = null,
        string? resumeSessionId = null,
        RuntimeKind? resumeSessionRuntime = null,
        string? resumeSessionProfileDirectory = null,
        AgentDiagnosticContext? diagnosticContext = null,
        IReadOnlyList<ChatImage>? images = null,
        bool keepSessionForChat = false)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        var effectivePriority = priority ?? (usesInteractiveSlot
            ? AgentExecutionPriority.Interactive
            : AgentExecutionPriority.Background);
        return gateway.ExecuteAsync(
            new AgentExecutionRequest(
                workingDirectory,
                prompt,
                effectivePriority,
                progress,
                outputSchema,
                credentialVariable,
                roleAssignment,
                ResumeSessionId: resumeSessionId,
                IsInteractive: usesInteractiveSlot,
                ArchiveSessionAfterCompletion: !keepSessionForChat,
                ResumeSessionRuntime: resumeSessionRuntime,
                ResumeSessionProfileDirectory: resumeSessionProfileDirectory,
                DiagnosticContext: diagnosticContext,
                Images: images),
            cancellationToken);
    }

    internal static Task<AgentRunResult> AnalyzeChatAsync(
        this IAgentExecutionGateway gateway,
        string workingDirectory,
        string prompt,
        JsonElement outputSchema,
        AgentRoleAssignment? roleAssignment,
        (string? SessionId, RuntimeKind? Runtime, string? ProfileDirectory) session,
        CancellationToken cancellationToken,
        AgentDiagnosticContext? diagnosticContext = null,
        IReadOnlyList<ChatImage>? images = null,
        IProgress<AgentRunEvent>? progress = null)
    {
        return gateway.AnalyzeAsync(workingDirectory, prompt, progress, outputSchema, null, cancellationToken,
            roleAssignment: roleAssignment, resumeSessionId: session.SessionId, resumeSessionRuntime: session.Runtime,
            resumeSessionProfileDirectory: session.ProfileDirectory, diagnosticContext: diagnosticContext,
            images: images, keepSessionForChat: true);
    }

    public static Task<AgentRunResult> ExecuteStageAsync(
        this IAgentExecutionGateway gateway,
        DispatchPermit permit,
        string prompt,
        IProgress<AgentRunEvent>? progress,
        JsonElement? outputSchema,
        string? credentialVariable,
        AgentRoleAssignment? roleAssignment,
        CancellationToken cancellationToken,
        string? resumeSessionId = null,
        TimeSpan? stallTimeout = null,
        bool? archiveSessionAfterCompletion = null,
        AgentDiagnosticContext? diagnosticContext = null,
        IReadOnlyList<ChatImage>? images = null,
        AgentSessionRef? developerSession = null)
#pragma warning restore RCS1231
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(permit);
        return gateway.ExecuteAsync(
            new AgentExecutionRequest(
                permit.WorkingDirectory,
                prompt,
                AgentExecutionPriority.Background,
                progress,
                outputSchema,
                credentialVariable,
                roleAssignment,
                permit,
                developerSession?.SessionId ?? resumeSessionId,
                stallTimeout,
                IsInteractive: false,
                ArchiveSessionAfterCompletion: archiveSessionAfterCompletion,
                ResumeSessionRuntime: developerSession?.Runtime,
                ResumeSessionProfileDirectory: developerSession?.ProfileDirectory,
                DiagnosticContext: diagnosticContext,
                Images: images),
            cancellationToken);
    }

#pragma warning disable RCS1231 // Delegates directly to async gateway without breaking optional named parameters.
    public static Task ArchiveSessionAsync(
        this IAgentExecutionGateway gateway,
        AgentRunResult? result,
        string? workingDirectory,
        CancellationToken cancellationToken,
        string? profileDirectory = null)
#pragma warning restore RCS1231
    {
        ArgumentNullException.ThrowIfNull(gateway);
        return AgentSessionRef.TryCreate(result, workingDirectory, profileDirectory) is { } session
            ? gateway.ArchiveSessionsAsync([session,], cancellationToken)
            : Task.CompletedTask;
    }

    public static async Task ArchiveSessionsAsync(
        this IAgentExecutionGateway gateway,
        IEnumerable<AgentSessionRef> sessions,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(sessions);

        var seen = new HashSet<AgentSessionRef>();
        foreach (var session in sessions)
        {
            if (!session.IsValid)
            {
                continue;
            }

            var normalized = session.Normalized();
            if (!seen.Add(normalized))
            {
                continue;
            }

            try
            {
                await gateway.ArchiveSessionAsync(
                    normalized.Runtime,
                    normalized.SessionId,
                    normalized.WorkingDirectory,
                    normalized.ProfileDirectory,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException
                or UnauthorizedAccessException or OperationCanceledException)
            {
                // Best-effort archive cleanup so one failing runtime never blocks remaining sessions or local cleanup.
            }
        }
    }
}