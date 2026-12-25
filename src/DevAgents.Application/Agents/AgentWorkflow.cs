// -----------------------------------------------------------------------
// <copyright file="AgentWorkflow.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Threading.Channels;

using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Runtimes;

using Microsoft.Extensions.Logging;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Agents;

[Singleton]
public sealed partial class AgentWorkflow(IEnumerable<IAgentRuntime> runtimes, RuntimeService settings,
    ILogger<AgentWorkflow> logger) : IAgentService
{
    private readonly Dictionary<RuntimeKind, IAgentRuntime> _runtimes = runtimes.ToDictionary(item => item.Kind);

    private readonly Channel<bool> _interactiveSlot = CreateInteractiveSlot();

    private readonly Channel<bool> _backgroundSlots = CreateBackgroundSlots(2);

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
        JsonElement? outputSchema, string? credentialVariable, CancellationToken cancellationToken, bool usesInteractiveSlot = true,
        AgentRoleAssignment? roleAssignment = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        var fullPath = Path.GetFullPath(workingDirectory);
        if (!Directory.Exists(fullPath))
        {
            LogMissingWorkspace();
            throw new DirectoryNotFoundException("The selected workspace does not exist.");
        }

        if (!usesInteractiveSlot)
        {
            return await RunAsync(fullPath, prompt, progress, outputSchema, credentialVariable, roleAssignment, cancellationToken)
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
            return await RunAsync(fullPath, prompt, progress, outputSchema, credentialVariable, roleAssignment, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _interactiveSlot.Writer.TryWrite(true);
        }
    }

    internal async Task<AgentRunResult> ExecuteStageAsync(
        DispatchPermit permit,
        string prompt,
        IProgress<AgentRunEvent>? progress,
        JsonElement? outputSchema,
        string? credentialVariable,
        AgentRoleAssignment? roleAssignment,
        CancellationToken cancellationToken,
        string? resumeSessionId = null,
        TimeSpan? stallTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(permit);
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        AgentEffectPolicy.ValidateFrame(permit.GrantedEffects, permit.ReadOnlyFrame);

        var fullPath = Path.GetFullPath(permit.WorkingDirectory);
        if (!Directory.Exists(fullPath))
        {
            LogMissingWorkspace();
            throw new DirectoryNotFoundException("The isolated Task worktree does not exist.");
        }

        await _backgroundSlots.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var prepared = await settings.PrepareRunAsync(
                fullPath, prompt, outputSchema, credentialVariable, cancellationToken, roleAssignment).ConfigureAwait(false);
            var request = prepared with
            {
                IsInteractive = false,
                AllowedEffects = permit.GrantedEffects,
                ResumeSessionId = resumeSessionId,
                StallTimeout = stallTimeout,
            };
            if (!_runtimes.TryGetValue(request.Preference.Runtime, out var runtime))
            {
                throw new InvalidOperationException($"Runtime {request.Preference.Runtime} is unavailable.");
            }

            using var stallCts = stallTimeout is { } stall && stall > TimeSpan.Zero
                ? new CancellationTokenSource(stall)
                : null;
            using var linkedCts = stallCts is not null
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stallCts.Token)
                : null;
            var effectiveToken = linkedCts?.Token ?? cancellationToken;
            IProgress<AgentRunEvent>? trackedProgress = progress;
            if (stallCts is not null && stallTimeout is { } activeStall)
            {
                trackedProgress = new Progress<AgentRunEvent>(evt =>
                {
                    try
                    {
                        stallCts.CancelAfter(activeStall);
                    }
                    catch (ObjectDisposedException)
                    {
                        // Execution already settled.
                    }

                    progress?.Report(evt);
                });
            }

            AgentRunResult result;
            try
            {
                result = permit.AllowsWrite
                    ? await runtime.RunWritableAsync(request, trackedProgress, effectiveToken).ConfigureAwait(false)
                    : await runtime.RunReadOnlyAsync(request, trackedProgress, effectiveToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested
                && stallCts?.IsCancellationRequested == true)
            {
                return new AgentRunResult(request.Preference.Runtime, request.Preference.ModelId,
                    request.Preference.ReasoningEffort, null, null, AgentRunStatus.Interrupted, true, null, [],
                    "The stage execution stalled without progress and was interrupted.");
            }

            if (result.Status == AgentRunStatus.UsageLimited)
            {
                await settings.RecordUsageLimitAsync(request.Preference.Runtime, request.AccountKey).ConfigureAwait(false);
            }

            return result;
        }
        finally
        {
            _backgroundSlots.Writer.TryWrite(true);
        }
    }

    private async Task<AgentRunResult> RunAsync(string fullPath, string prompt, IProgress<AgentRunEvent>? progress,
        JsonElement? outputSchema, string? credentialVariable, AgentRoleAssignment? roleAssignment, CancellationToken cancellationToken)
    {
        var preferredRuntime = roleAssignment?.Runtime ?? settings.State.Preference.Runtime;
        LogAnalysisStarted(preferredRuntime);
        try
        {
            var request = await settings.PrepareRunAsync(
                fullPath, prompt, outputSchema, credentialVariable, cancellationToken, roleAssignment).ConfigureAwait(false);
            if (!_runtimes.TryGetValue(request.Preference.Runtime, out var runtime))
            {
                throw new InvalidOperationException($"Runtime {request.Preference.Runtime} is unavailable.");
            }

            var result = await runtime.RunReadOnlyAsync(request, progress, cancellationToken).ConfigureAwait(false);
            if (result.Status == AgentRunStatus.UsageLimited)
            {
                await settings.RecordUsageLimitAsync(request.Preference.Runtime, request.AccountKey).ConfigureAwait(false);
            }

            LogAnalysisFinished((result.Status is AgentRunStatus.Completed or AgentRunStatus.Canceled) && !result.IsPartial
                ? LogLevel.Information : LogLevel.Warning, result.Runtime, result.Status, result.IsPartial);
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

    [LoggerMessage(
        Message = "Read-only analysis ({Runtime}) finished with status {Status}; partial: {IsPartial}.")]
    private partial void LogAnalysisFinished(
        LogLevel level, RuntimeKind runtime, AgentRunStatus status, bool isPartial);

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

    private static Channel<bool> CreateBackgroundSlots(int capacity)
    {
        var slot = Channel.CreateBounded<bool>(capacity);
        for (var i = 0; i < capacity; i++)
        {
            slot.Writer.TryWrite(true);
        }

        return slot;
    }

    [Singleton<IAgentService>]
    internal static IAgentService AsContract(AgentWorkflow service)
    {
        return service;
    }
}