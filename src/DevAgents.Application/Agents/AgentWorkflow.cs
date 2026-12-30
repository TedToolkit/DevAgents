// -----------------------------------------------------------------------
// <copyright file="AgentWorkflow.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Threading.Channels;

using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Diagnostics;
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

    private readonly IAiRunDiagnosticStore? _diagnosticStore;

    private readonly TimeProvider _time;

    private readonly Channel<bool> _interactiveSlot = CreateSlots(1);

    private readonly Channel<bool> _userActionSlots = CreateSlots(4);

    private readonly DynamicConcurrencyGate _agentGate;

    public AgentWorkflow(
        IEnumerable<IAgentRuntime> runtimes,
        RuntimeService settings,
        ILogger<AgentWorkflow> logger,
        IAiRunDiagnosticStore? diagnosticStore = null,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(runtimes);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(logger);
        _runtimes = runtimes.ToDictionary(item => item.Kind);
        _settings = settings;
        _logger = logger;
        _diagnosticStore = diagnosticStore;
        _time = time ?? TimeProvider.System;
        _agentGate = new(() => _settings.State.Preference.EffectiveMaxConcurrentAgents);
        _settings.Changed += OnSettingsChanged;
    }

    public bool InteractiveBusy
    {
        get
        {
            return _interactiveSlot.Reader.Count == 0;
        }
    }

    public (RuntimeKind? Runtime, string? ModelId, string? ReasoningEffort) PreviewExecutor(AgentRoleAssignment? assignment)
    {
        var state = _settings.State;
        if (assignment is null)
        {
            var preference = RuntimeDispatchPolicy.NormalizePreference(state.Snapshot, state.Preference);
            var model = preference.ModelId ?? state.Snapshot.Models.FirstOrDefault(item => item.IsDefault)?.Id;
            return (preference.Runtime, model, preference.ReasoningEffort);
        }

        var choice = _settings.PreviewAssignment(assignment)?.Selection;
        var profileId = choice?.ProfileId ?? assignment.ProfileId;
        var runtime = choice?.Runtime ?? assignment.Runtime
            ?? state.AllRuntimes.FirstOrDefault(item => item.ProfileId == profileId)?.Runtime ?? state.Preference.Runtime;
        var snapshot = state.AllRuntimes.FirstOrDefault(item => item.Runtime == runtime
            && (profileId is null || item.ProfileId == profileId));
        var modelId = choice is null ? assignment.ModelId : choice.ModelId;
        return (runtime, modelId ?? snapshot?.Models.FirstOrDefault(item => item.IsDefault)?.Id,
            choice is null ? assignment.ReasoningEffort : choice.ReasoningEffort);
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

    public Task<bool> IsSessionArchivedAsync(
        RuntimeKind runtime, string sessionId, string workingDirectory, string? profileDirectory,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || !_runtimes.TryGetValue(runtime, out var agentRuntime))
        {
            return Task.FromResult(false);
        }

        return agentRuntime.IsSessionArchivedAsync(sessionId, workingDirectory, profileDirectory, cancellationToken);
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

        var lane = request.Priority switch
        {
            AgentExecutionPriority.Interactive => _interactiveSlot,
            AgentExecutionPriority.UserAction => _userActionSlots,
            _ => null,
        };
        var ownsLane = false;
        var admitted = false;
        var waiting = false;
        try
        {
            // Reserve the narrower lane first so a second chat never occupies a global slot while waiting.
            if (lane is not null)
            {
                var turn = lane.Reader.ReadAsync(cancellationToken);
                if (!turn.IsCompleted)
                {
                    waiting = true;
                    ReportWait(true);
                }

                ownsLane = await turn.ConfigureAwait(false);
            }

            var admission = _agentGate.AcquireAsync(cancellationToken);
            if (!waiting && !admission.IsCompleted)
            {
                waiting = true;
                ReportWait(true);
            }

            admitted = await admission.ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (waiting)
            {
                waiting = false;
                ReportWait(false);
            }

            return await ExecuteInSlotAsync(fullPath, request, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!admitted && cancellationToken.IsCancellationRequested)
        {
            LogAnalysisCanceled();
            throw;
        }
        finally
        {
            if (admitted)
            {
                _agentGate.Release();
            }

            if (ownsLane)
            {
                lane!.Writer.TryWrite(true);
            }

            if (waiting)
            {
                ReportWait(false);
            }
        }
    }

    private void ReportWait(bool waiting)
    {
        try
        {
            AgentQueueObservation.Report(waiting);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            LogObserverFailure(exception.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Agent queue observer failed ({ExceptionType}).")]
    private partial void LogObserverFailure(string exceptionType);

    private async Task<AgentRunResult> ExecuteInSlotAsync(
        string fullPath, AgentExecutionRequest request, CancellationToken cancellationToken)
    {
        var diagnosticRunId = $"run-{Guid.NewGuid().ToString("N")[..12]}";
        var startedAt = _time.GetUtcNow();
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
                    RecordDiagnosticRun(diagnosticRunId, startedAt, fullPath, request, lastUsageLimited, null);
                    LogRunDiagnosticIfEnabled(
                        LogLevel.Warning, diagnosticRunId, lastUsageLimited.Runtime.ToString(),
                        lastUsageLimited.ModelId ?? "-", lastUsageLimited.Status.ToString(), startedAt, request);
                    return lastUsageLimited;
                }

                var runRequest = BuildRuntimeRequest(prepared, request, effectiveStall);
                var result = await DispatchToRuntimeAsync(runRequest, request, effectiveStall, cancellationToken)
                    .ConfigureAwait(false);

                if (result.Status == AgentRunStatus.UsageLimited)
                {
                    await _settings.RecordUsageLimitAsync(
                        runRequest.Preference.Runtime, runRequest.AccountKey, runRequest.Preference.SelectedProfileId,
                        runRequest.Preference.ModelId)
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
                                    fallbackRequest.Preference.SelectedProfileId,
                                    fallbackRequest.Preference.ModelId).ConfigureAwait(false);
                            }
                        }
                    }
                }

                if (request.Permit is null)
                {
                    LogAnalysisFinished((result.Status is AgentRunStatus.Completed or AgentRunStatus.Canceled) && !result.IsPartial
                        ? LogLevel.Information : LogLevel.Warning, result.Runtime, result.Status, result.IsPartial);
                }

                RecordDiagnosticRun(diagnosticRunId, startedAt, fullPath, request, result, null);
                var runLogLevel = (result.Status is AgentRunStatus.Completed or AgentRunStatus.Canceled) && !result.IsPartial
                    ? LogLevel.Information
                    : LogLevel.Warning;
                LogRunDiagnosticIfEnabled(
                    runLogLevel,
                    diagnosticRunId,
                    result.Runtime.ToString(),
                    result.ModelId ?? "-",
                    result.Status.ToString(),
                    startedAt,
                    request);

                return result;
            }
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
        {
            LogAnalysisCanceled();
            RecordDiagnosticRun(diagnosticRunId, startedAt, fullPath, request, null, exception, "Canceled");
            LogRunDiagnosticIfEnabled(
                LogLevel.Information, diagnosticRunId, preferredRuntime.ToString(), "-", "Canceled", startedAt, request);
            throw;
        }
        catch (Exception exception)
        {
            if (request.Permit is null)
            {
                LogAnalysisFailed(exception.GetType().Name);
            }

            RecordDiagnosticRun(diagnosticRunId, startedAt, fullPath, request, null, exception, "Faulted");
            LogRunDiagnosticIfEnabled(
                LogLevel.Warning, diagnosticRunId, preferredRuntime.ToString(), "-", "Faulted", startedAt, request);
            throw;
        }
    }

    private static AgentRunRequest BuildRuntimeRequest(
        AgentRunRequest prepared, AgentExecutionRequest request, TimeSpan? effectiveStall)
    {
        var canResume = !string.IsNullOrWhiteSpace(request.ResumeSessionId)
            && (request.ResumeSessionRuntime is null || request.ResumeSessionRuntime == prepared.Preference.Runtime)
            && (request.ResumeSessionProfileDirectory is null
                || string.Equals(request.ResumeSessionProfileDirectory, prepared.ProfileDirectory, StringComparison.OrdinalIgnoreCase));
        if (request.Images is { Count: > 0, } && prepared.Preference.Runtime != RuntimeKind.Codex)
        {
            throw new InvalidOperationException("This runtime cannot accept images. Choose a vision-capable Codex model.");
        }

        return prepared with
        {
            Images = request.Images,
            IsInteractive = request.IsInteractive,
            AllowedEffects = request.Permit?.GrantedEffects ?? prepared.AllowedEffects,
            ResumeSessionId = canResume ? request.ResumeSessionId : null,
            StallTimeout = effectiveStall,
            ArchiveSessionAfterCompletion = request.ArchiveSessionAfterCompletion ?? true,
            SessionTitle = BuildSessionTitle(request),
        };
    }

    private static string BuildSessionTitle(AgentExecutionRequest request)
    {
        // Only use application-defined categories and numeric identifiers. Prompts may contain private data.
        var context = request.DiagnosticContext;
        var activity = context?.Source switch
        {
            "Chat" => "Chat",
            "TaskPreparation" => "Task preparation",
            "TaskWorkflow" => "Task",
            "IssueAnalysis" => "Issue analysis",
            "ReviewWorkflow" => "Review",
            _ => request.ArchiveSessionAfterCompletion == false && request.IsInteractive ? "Chat" : "Analysis",
        };
        var subject = context?.ObjectKind is "Task" or "Issue" && activity == "Chat" ? $" {context.ObjectKind}" : "";
        return context?.ObjectId is { } id
            ? FormattableString.Invariant($"[DevAgents] {activity}{subject} #{id}")
            : $"[DevAgents] {activity}";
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
            var result = request.Permit?.AllowsWrite == true
                ? await runtime.RunWritableAsync(runRequest, trackedProgress, effectiveToken).ConfigureAwait(false)
                : await runtime.RunReadOnlyAsync(runRequest, trackedProgress, effectiveToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(result.ProfileDirectory) && !string.IsNullOrWhiteSpace(runRequest.ProfileDirectory))
            {
                result = result with { ProfileDirectory = runRequest.ProfileDirectory, };
            }

            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested
            && stallCts?.IsCancellationRequested == true)
        {
            return new AgentRunResult(runRequest.Preference.Runtime, runRequest.Preference.ModelId,
                runRequest.Preference.ReasoningEffort, null, null, AgentRunStatus.Interrupted, true, null, [],
                "The stage execution stalled without progress and was interrupted.",
                ProfileDirectory: runRequest.ProfileDirectory);
        }
    }

    private void OnSettingsChanged(object? sender, RuntimeStateChangedEventArgs args)
    {
        _agentGate.NotifyLimitChanged();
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

    [LoggerMessage(Message = "AI run {DiagnosticRunId} ({Context}) finished via {Runtime}/{ModelId} with {Status} in {DurationMs}ms.")]
    private partial void LogDiagnosticRunRecorded(
        LogLevel level,
        string diagnosticRunId,
        string runtime,
        string modelId,
        string status,
        long durationMs,
        string context);

    private void LogRunDiagnosticIfEnabled(
        LogLevel level,
        string diagnosticRunId,
        string runtime,
        string modelId,
        string status,
        in DateTimeOffset startedAt,
        AgentExecutionRequest request)
    {
        if (!_logger.IsEnabled(level))
        {
            return;
        }

        var elapsedMs = GetElapsedMs(startedAt);
        var contextLabel = FormatRunContextLabel(request);
        LogDiagnosticRunRecorded(
            level,
            diagnosticRunId,
            runtime,
            modelId,
            status,
            elapsedMs,
            contextLabel);
    }

    private long GetElapsedMs(in DateTimeOffset startedAt)
    {
        return Math.Max(0L, (long)(_time.GetUtcNow() - startedAt).TotalMilliseconds);
    }

    private static string FormatRunContextLabel(AgentExecutionRequest request)
    {
        if (request.DiagnosticContext is { } ctx)
        {
            var label = string.Join("/", new[] { ctx.Source, ctx.Stage, ctx.Role, }
                .Where(static item => !string.IsNullOrWhiteSpace(item)));
            if (!string.IsNullOrWhiteSpace(label))
            {
                return label;
            }
        }

        return request.Priority.ToString();
    }

    private void RecordDiagnosticRun(
        string diagnosticRunId,
        in DateTimeOffset startedAt,
        string fullPath,
        AgentExecutionRequest request,
        AgentRunResult? result,
        Exception? exception,
        string? fallbackStatus = null)
    {
        if (_diagnosticStore is null)
        {
            return;
        }

        try
        {
            var finishedAt = _time.GetUtcNow();
            var durationMs = Math.Max(0L, (long)(finishedAt - startedAt).TotalMilliseconds);
            var toolCalls = result?.ToolCalls
                .Select(call => new AiRunDiagnosticToolCall(
                    call.Server,
                    call.Tool,
                    call.Status.ToString()))
                .ToArray() ?? Array.Empty<AiRunDiagnosticToolCall>();

            var record = new AiRunDiagnosticRecord(
                SchemaVersion: 1,
                DiagnosticRunId: diagnosticRunId,
                StartedAt: startedAt,
                FinishedAt: finishedAt,
                DurationMs: durationMs,
                WorkingDirectory: fullPath,
                Priority: request.Priority.ToString(),
                IsInteractive: request.IsInteractive,
                Context: request.DiagnosticContext,
                Runtime: result?.Runtime,
                ModelId: result?.ModelId,
                ReasoningEffort: result?.ReasoningEffort,
                SessionId: result?.SessionId,
                ProviderRunId: result?.RunId,
                Status: result?.Status.ToString() ?? fallbackStatus ?? "Unknown",
                IsPartial: result?.IsPartial ?? false,
                TokenUsage: result?.TokenUsage,
                PromptLength: request.Prompt.Length,
                Prompt: DiagnosticTextSanitizer.Sanitize(request.Prompt, 65_536),
                FinalResponse: result?.FinalResponse is null
                    ? null
                    : DiagnosticTextSanitizer.Sanitize(result.FinalResponse, 65_536),
                Diagnostic: result?.Diagnostic is null
                    ? null
                    : DiagnosticTextSanitizer.Sanitize(result.Diagnostic, 8192),
                ExceptionType: exception?.GetType().Name,
                ExceptionMessage: exception is null
                    ? null
                    : DiagnosticTextSanitizer.Sanitize(exception.Message, 4096),
                ToolCalls: toolCalls);

            _diagnosticStore.Write(record);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Never allow diagnostic persistence failures to interrupt execution.
        }
    }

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