// -----------------------------------------------------------------------
// <copyright file="AgentWorkflow.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Threading.Channels;

using Microsoft.Extensions.Logging;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Contracts.Services;
using TedToolkit.DevAgents.Application.Runtimes;

namespace TedToolkit.DevAgents.Application.Agents;

[Singleton]
public sealed partial class AgentWorkflow(IAgentRuntime runtime, RuntimeService settings,
    ILogger<AgentWorkflow> logger) : IAgentService
{
    private readonly Channel<bool> _interactiveSlot = CreateInteractiveSlot();

    public bool InteractiveBusy
    {
        get
        {
            return _interactiveSlot.Reader.Count == 0;
        }
    }

    public Task<AgentRunResult> AnalyzeAsync(
        string workingDirectory, string prompt, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken)
    {
        return AnalyzeAsync(workingDirectory, prompt, progress, null, null, cancellationToken);
    }

    internal async Task<AgentRunResult> AnalyzeAsync(
        string workingDirectory, string prompt, IProgress<AgentRunEvent>? progress,
        JsonElement? outputSchema, string? credentialVariable, CancellationToken cancellationToken, bool isInteractive = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        var fullPath = Path.GetFullPath(workingDirectory);
        if (!Directory.Exists(fullPath))
        {
            LogMissingWorkspace();
            throw new DirectoryNotFoundException("The selected workspace does not exist.");
        }

        if (!isInteractive)
        {
            return await RunAsync(fullPath, prompt, progress, outputSchema, credentialVariable, false, cancellationToken)
                .ConfigureAwait(false);
        }

        try
        {
            await _interactiveSlot.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            LogAnalysisCanceled();
            throw;
        }

        try
        {
            return await RunAsync(fullPath, prompt, progress, outputSchema, credentialVariable, true, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _interactiveSlot.Writer.TryWrite(true);
        }
    }

    private async Task<AgentRunResult> RunAsync(string fullPath, string prompt, IProgress<AgentRunEvent>? progress,
        JsonElement? outputSchema, string? credentialVariable, bool isInteractive, CancellationToken cancellationToken)
    {
        LogAnalysisStarted(runtime.Kind);
        try
        {
            var request = await settings.PrepareRunAsync(fullPath, prompt, outputSchema, credentialVariable, cancellationToken,
                isInteractive)
                .ConfigureAwait(false);
            var result = await runtime.RunReadOnlyAsync(request, progress, cancellationToken).ConfigureAwait(false);
            if (result.Status == AgentRunStatus.UsageLimited)
            {
                await settings.RecordUsageLimitAsync(request.AccountKey).ConfigureAwait(false);
            }

            LogAnalysisFinished((result.Status is AgentRunStatus.Completed or AgentRunStatus.Canceled) && !result.IsPartial
                ? LogLevel.Information : LogLevel.Warning, result.Status, result.IsPartial);
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            LogAnalysisCanceled();
            throw;
        }
        catch (Exception exception)
        {
            LogAnalysisFailed(exception.GetType().Name);
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Analysis rejected because the workspace does not exist.")]
    private partial void LogMissingWorkspace();

    [LoggerMessage(Level = LogLevel.Information, Message = "Starting read-only analysis using {Runtime}.")]
    private partial void LogAnalysisStarted(RuntimeKind runtime);

    [LoggerMessage(Message = "Read-only analysis finished with status {Status}; partial: {IsPartial}.")]
    private partial void LogAnalysisFinished(LogLevel level, AgentRunStatus status, bool isPartial);

    [LoggerMessage(Level = LogLevel.Information, Message = "Read-only analysis canceled.")]
    private partial void LogAnalysisCanceled();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Read-only analysis could not complete ({ExceptionType}).")]
    private partial void LogAnalysisFailed(string exceptionType);

    private static Channel<bool> CreateInteractiveSlot()
    {
        var slot = Channel.CreateBounded<bool>(1);
        slot.Writer.TryWrite(true);
        return slot;
    }

    [Singleton<IAgentService>]
    internal static IAgentService AsContract(AgentWorkflow service)
    {
        return service;
    }
}