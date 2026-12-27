// -----------------------------------------------------------------------
// <copyright file="AgentExecutionGatewayExtensions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;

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
        AgentExecutionPriority? priority = null)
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
                IsInteractive: usesInteractiveSlot),
            cancellationToken);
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
        bool? archiveSessionAfterCompletion = null)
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
                resumeSessionId,
                stallTimeout,
                IsInteractive: false,
                ArchiveSessionAfterCompletion: archiveSessionAfterCompletion),
            cancellationToken);
    }
}