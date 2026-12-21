// -----------------------------------------------------------------------
// <copyright file="AgentWorkflow.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Contracts.Services;
using TedToolkit.DevAgents.Application.Runtimes;

namespace TedToolkit.DevAgents.Application.Agents;

[Singleton]
public sealed class AgentWorkflow(IAgentRuntime runtime, RuntimeService settings) : IAgentService
{
    public Task<AgentRunResult> AnalyzeAsync(
        string workingDirectory, string prompt, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken)
    {
        return AnalyzeAsync(workingDirectory, prompt, progress, null, null, cancellationToken);
    }

    internal async Task<AgentRunResult> AnalyzeAsync(
        string workingDirectory, string prompt, IProgress<AgentRunEvent>? progress,
        JsonElement? outputSchema, string? credentialVariable, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        var fullPath = Path.GetFullPath(workingDirectory);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException("The selected workspace does not exist.");
        }

        var request = await settings.PrepareRunAsync(fullPath, prompt, outputSchema, credentialVariable, cancellationToken)
            .ConfigureAwait(false);
        var result = await runtime.RunReadOnlyAsync(request, progress, cancellationToken).ConfigureAwait(false);
        if (result.Status == AgentRunStatus.UsageLimited)
        {
            await settings.RecordUsageLimitAsync(request.AccountKey).ConfigureAwait(false);
        }

        return result;
    }

    [Singleton<IAgentService>]
    internal static IAgentService AsContract(AgentWorkflow service)
    {
        return service;
    }
}