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
public sealed partial class AgentWorkflow : IAgentService, IAgentExecutionGateway
{
    private readonly Dictionary<RuntimeKind, IAgentRuntime> _runtimes;

    private readonly RuntimeService _settings;

    private readonly ILogger<AgentWorkflow> _logger;

    private readonly Channel<bool> _interactiveSlot = CreateSlots(1);

    private readonly Channel<bool> _userActionSlots = CreateSlots(2);

    private readonly Lock _backgroundLock = new();

    private TaskCompletionSource _backgroundSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private int _activeBackgroundCount;

    public AgentWorkflow(IEnumerable<IAgentRuntime> runtimes, RuntimeService settings, ILogger<AgentWorkflow> logger)
    {
        ArgumentNullException.ThrowIfNull(runtimes);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(logger);
        _runtimes = runtimes.ToDictionary(item => item.Kind);
        _settings = settings;
        _logger = logger;
        _settings.Changed += OnSettingsChanged;
    }

    public bool InteractiveBusy
    {
        get
        {
            return _interactiveSlot.Reader.Count == 0;
        }
    }

    public Task ArchiveSessionAsync(
        RuntimeKind runtime, string sessionId, string workingDirectory, string? profileDirectory,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || !_runtimes.TryGetValue(runtime, out var agentRuntime))
        {
            return Task.CompletedTask;
        }

        return agentRuntime.ArchiveSessionAsync(sessionId, workingDirectory, profileDirectory, cancellationToken);
    }

    public Task<AgentRunResult> AnalyzeAsync(
        string workingDirectory, string prompt, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken)
    {
        return AgentExecutionGatewayExtensions.AnalyzeAsync(
            this, workingDirectory, prompt, progress, null, null, cancellationToken);
    }

    public async Task<AgentRunResult> ExecuteAsync(AgentExecutionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Prompt);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.WorkingDirectory);
        if (request.Permit is { } permit)
        {
            AgentEffectPolicy.ValidateFrame(permit.GrantedEffects, permit.ReadOnlyFrame);
        }

        var fullPath = Path.GetFullPath(request.WorkingDirectory);
        if (!Directory.Exists(fullPath))
        {
            LogMissingWorkspace();
            throw new DirectoryNotFoundException(request.Permit is not null
                ? "The isolated Task worktree does not exist."
                : "The selected workspace does not exist.");
        }

        if (request.Priority is AgentExecutionPriority.Interactive or AgentExecutionPriority.UserAction)
        {
            var slotChannel = request.Priority == AgentExecutionPriority.Interactive ? _interactiveSlot : _userActionSlots;
            try
            {
                await slotChannel.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                LogAnalysisCanceled();
                throw;
            }

            try
            {
                return await ExecuteInSlotAsync(fullPath, request, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                slotChannel.Writer.TryWrite(true);
            }
        }

        try
        {
            await AcquireBackgroundSlotAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            LogAnalysisCanceled();
            throw;
        }

        try
        {
            return await ExecuteInSlotAsync(fullPath, request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ReleaseBackgroundSlot();
        }
    }

    private async Task<AgentRunResult> ExecuteInSlotAsync(
        string fullPath, AgentExecutionRequest request, CancellationToken cancellationToken)
    {
        var preferredRuntime = request.RoleAssignment?.Runtime ?? _settings.State.Preference.Runtime;
        if (request.Permit is null)
        {
            LogAnalysisStarted(preferredRuntime);
        }

        try
        {
            var effectiveStall = request.StallTimeout;
            var totalCandidates = request.RoleAssignment?.ResolveCandidates().Count ?? 1;
            HashSet<int>? attempted = totalCandidates > 1 ? [] : null;
            AgentRunResult? lastUsageLimited = null;

            while (true)
            {
                AgentRunRequest prepared;
                int candidateIndex;
                try
                {
                    (prepared, candidateIndex) = await _settings.PrepareRunWithCandidateAsync(
                        fullPath, request.Prompt, request.OutputSchema, request.CredentialVariable,
                        cancellationToken, request.RoleAssignment, attempted).ConfigureAwait(false);
                }
                catch (InvalidOperationException) when (lastUsageLimited is not null)
                {
                    return lastUsageLimited;
                }

                var runRequest = BuildRuntimeRequest(prepared, request, effectiveStall);
                var result = await DispatchToRuntimeAsync(runRequest, request, effectiveStall, cancellationToken)
                    .ConfigureAwait(false);

                if (result.Status == AgentRunStatus.UsageLimited)
                {
                    await _settings.RecordUsageLimitAsync(
                        runRequest.Preference.Runtime, runRequest.AccountKey, runRequest.Preference.SelectedProfileId)
                        .ConfigureAwait(false);
                    if (attempted is not null)
                    {
                        attempted.Add(candidateIndex);
                        if (attempted.Count < totalCandidates)
                        {
                            lastUsageLimited = result;
                            continue;
                        }
                    }
                    else if (request.RoleAssignment is null)
                    {
                        var fallbackPrepared = await _settings.TryPrepareFallbackRunAsync(
                            fullPath, request.Prompt, request.OutputSchema, request.CredentialVariable,
                            runRequest.Preference.SelectedProfileId, cancellationToken).ConfigureAwait(false);
                        if (fallbackPrepared is not null)
                        {
                            var fallbackRequest = BuildRuntimeRequest(fallbackPrepared, request, effectiveStall);
                            result = await DispatchToRuntimeAsync(fallbackRequest, request, effectiveStall, cancellationToken)
                                .ConfigureAwait(false);
                            if (result.Status == AgentRunStatus.UsageLimited)
                            {
                                await _settings.RecordUsageLimitAsync(
                                    fallbackRequest.Preference.Runtime,
                                    fallbackRequest.AccountKey,
                                    fallbackRequest.Preference.SelectedProfileId).ConfigureAwait(false);
                            }
                        }
                    }
                }

                if (request.Permit is null)
                {
                    LogAnalysisFinished((result.Status is AgentRunStatus.Completed or AgentRunStatus.Canceled) && !result.IsPartial
                        ? LogLevel.Information : LogLevel.Warning, result.Runtime, result.Status, result.IsPartial);
                }

                return result;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            LogAnalysisCanceled();
            throw;
        }
        catch (Exception exception)
        {
            if (request.Permit is null)
            {
                LogAnalysisFailed(exception.GetType().Name);
            }

            throw;
        }
    }

    private static AgentRunRequest BuildRuntimeRequest(
        AgentRunRequest prepared, AgentExecutionRequest request, TimeSpan? effectiveStall)
    {
        return prepared with
        {
            IsInteractive = request.IsInteractive,
            AllowedEffects = request.Permit?.GrantedEffects ?? prepared.AllowedEffects,
            ResumeSessionId = request.ResumeSessionId,
            StallTimeout = effectiveStall,
            ArchiveSessionAfterCompletion = request.ArchiveSessionAfterCompletion ?? !request.IsInteractive,
        };
    }

    private async Task<AgentRunResult> DispatchToRuntimeAsync(
        AgentRunRequest runRequest, AgentExecutionRequest request, TimeSpan? stallTimeout, CancellationToken cancellationToken)
    {
        if (!_runtimes.TryGetValue(runRequest.Preference.Runtime, out var runtime))
        {
            throw new InvalidOperationException($"Runtime {runRequest.Preference.Runtime} is unavailable.");
        }

        using var stallCts = stallTimeout is { } stall && stall > TimeSpan.Zero
            ? new CancellationTokenSource(stall)
            : null;
        using var linkedCts = stallCts is not null
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stallCts.Token)
            : null;
        var effectiveToken = linkedCts?.Token ?? cancellationToken;
        var trackedProgress = request.Progress;
        if (stallCts is not null && stallTimeout is { } activeStall)
        {
            trackedProgress = new SynchronousProgress<AgentRunEvent>(evt =>
            {
                try
                {
                    stallCts.CancelAfter(activeStall);
                }
                catch (ObjectDisposedException)
                {
                    // Execution already settled.
                }

                request.Progress?.Report(evt);
            });
        }

        try
        {
            return request.Permit?.AllowsWrite == true
                ? await runtime.RunWritableAsync(runRequest, trackedProgress, effectiveToken).ConfigureAwait(false)
                : await runtime.RunReadOnlyAsync(runRequest, trackedProgress, effectiveToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested
            && stallCts?.IsCancellationRequested == true)
        {
            return new AgentRunResult(runRequest.Preference.Runtime, runRequest.Preference.ModelId,
                runRequest.Preference.ReasoningEffort, null, null, AgentRunStatus.Interrupted, true, null, [],
                "The stage execution stalled without progress and was interrupted.");
        }
    }

    private async Task AcquireBackgroundSlotAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            Task waitTask;
            lock (_backgroundLock)
            {
                var limit = Math.Max(2, _settings.State.Preference.EffectiveMaxConcurrentTasks);
                if (_activeBackgroundCount < limit)
                {
                    _activeBackgroundCount++;
                    return;
                }

                waitTask = _backgroundSignal.Task;
            }

            await waitTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private void ReleaseBackgroundSlot()
    {
        lock (_backgroundLock)
        {
            if (_activeBackgroundCount > 0)
            {
                _activeBackgroundCount--;
            }

            PulseBackgroundWaitersLocked();
        }
    }

    private void OnSettingsChanged(object? sender, RuntimeStateChangedEventArgs args)
    {
        lock (_backgroundLock)
        {
            PulseBackgroundWaitersLocked();
        }
    }

    private void PulseBackgroundWaitersLocked()
    {
        var previous = _backgroundSignal;
        _backgroundSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        previous.TrySetResult();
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

    private static Channel<bool> CreateSlots(int capacity)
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

    [Singleton<IAgentExecutionGateway>]
    internal static IAgentExecutionGateway AsGateway(AgentWorkflow service)
    {
        return service;
    }
}