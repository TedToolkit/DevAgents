// -----------------------------------------------------------------------
// <copyright file="AcpAgentRuntime.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.EngineeringTools;
using DevAgents.Application.Runtimes;

using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Agents;

[Singleton<IAgentRuntime>(Mode = ServiceRegistrationMode.TryAddEnumerable)]
public sealed class AcpAgentRuntime(
    AcpRuntimeOptions options,
    TimeProvider time,
    IEngineeringToolLocator tools,
    IOptions<AgentRuntimeOptions>? runtimeOptions = null) : IAgentRuntime
{
    private const int PROTOCOL_VERSION = 1;

    private static readonly Encoding _utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private static readonly string[] _scrubbedHostEnvironmentVariables =
    [
        "GITHUB_TOKEN",
        "GH_TOKEN",
        "GITLAB_TOKEN",
        "DEVAGENTS_GITHUB_TOKEN",
        "DEVAGENTS_GITLAB_TOKEN",
    ];

    private readonly AgentRuntimeOptions _runtimeOptions = runtimeOptions?.Value ?? new();

    public event EventHandler? CapabilitiesChanged
    {
        add
        {
        }

        remove
        {
        }
    }

    public RuntimeKind Kind
    {
        get
        {
            return RuntimeKind.Acp;
        }
    }

    public Task<RuntimeSnapshot> InspectAsync(
        string workingDirectory, string? credentialVariable, CancellationToken cancellationToken)
    {
        return Task.FromResult(Unavailable(
            RuntimeConnection.MissingRuntime,
            "External ACP runtime requires a configured profile."));
    }

    public async Task<RuntimeSnapshot> InspectAsync(
        RuntimeAccountProfile profile, string workingDirectory, string? credentialVariable, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (string.IsNullOrWhiteSpace(profile.Executable))
        {
            return Unavailable(
                RuntimeConnection.MissingRuntime,
                "External ACP command is not configured.",
                profile);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_runtimeOptions.GeminiProbeTimeout);
        try
        {
            using var process = StartProcess(profile, workingDirectory, credentialVariable);
            _ = process.StandardError.ReadToEndAsync(CancellationToken.None);
            var rpc = new AcpJsonRpcClient(process.StandardOutput, process.StandardInput);
            await using var rpcLifetime = rpc.ConfigureAwait(false);
            try
            {
                var initResult = await rpc.SendRequestAsync(
                    "initialize",
                    CreateInitializeParams(),
                    AcpJsonContext.Default.JsonRpcRequestInitializeParams,
                    timeout.Token).ConfigureAwait(false);

                var (agentName, agentVersion, supportsMcp, supportsLoadSession) = ParseInitializeResult(initResult);
                var models = ExtractModels(initResult);
                if (models.Count == 0)
                {
                    try
                    {
                        var sessionResult = await rpc.SendRequestAsync(
                            "session/new",
                            new AcpProtocolModels.SessionNewParams(Path.GetFullPath(workingDirectory), []),
                            AcpJsonContext.Default.JsonRpcRequestSessionNewParams,
                            timeout.Token).ConfigureAwait(false);
                        models = ExtractModels(sessionResult);
                    }
                    catch (Exception exception) when (IsExecutionFailure(exception))
                    {
                        // Model discovery via session/new is best-effort.
                    }
                }

                var displayName = !string.IsNullOrWhiteSpace(profile.DisplayName)
                    ? profile.DisplayName.Trim()
                    : agentName ?? profile.Executable.Trim();
                var plan = !string.IsNullOrWhiteSpace(agentName) && !string.IsNullOrWhiteSpace(agentVersion)
                    ? $"{agentName} {agentVersion}"
                    : agentName ?? "ACP";
                var capabilities = new RuntimeCapabilities(
                    SupportsQuotaTelemetry: false,
                    SupportsNativeStructuredOutput: false,
                    SupportsNativeMcp: supportsMcp,
                    SandboxEnforcement: RuntimeSandboxLevel.HarnessOnly);
                var passengerAvailable = FindPassenger() is not null;
                _ = supportsLoadSession;

                return new(
                    RuntimeKind.Acp,
                    RuntimeConnection.Connected,
                    passengerAvailable,
                    $"acp:{profile.Id:N}",
                    plan,
                    ObservationState.Current,
                    time.GetUtcNow(),
                    models,
                    new RuntimeUsage(ObservationState.Unknown, null, [], null, false),
                    null,
                    profile.Id,
                    displayName,
                    true,
                    RuntimeBillingMode.UserManaged,
                    capabilities);
            }
            finally
            {
                TerminateProcess(process);
            }
        }
        catch (Exception exception) when (IsMissingExecutable(exception))
        {
            return Unavailable(
                RuntimeConnection.MissingRuntime,
                $"ACP executable '{profile.Executable}' was not found on PATH.",
                profile);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Unavailable(
                RuntimeConnection.Failed,
                $"ACP agent '{profile.DisplayName ?? profile.Executable}' timed out during handshake.",
                profile);
        }
        catch (Exception exception) when (IsExecutionFailure(exception))
        {
            return Unavailable(
                RuntimeConnection.Failed,
                $"ACP agent '{profile.DisplayName ?? profile.Executable}' failed: {exception.Message}",
                profile);
        }
    }

    public Task<RuntimeSnapshot> SignInAsync(IProgress<Uri> browser, CancellationToken cancellationToken)
    {
        return Task.FromException<RuntimeSnapshot>(
            new NotSupportedException("External ACP agents manage authentication outside DevAgents."));
    }

    public Task<AgentRunResult> RunReadOnlyAsync(
        AgentRunRequest request, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RunCoreAsync(request, writable: false, progress, cancellationToken);
    }

    public Task<AgentRunResult> RunWritableAsync(
        AgentRunRequest request, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RunCoreAsync(request, writable: true, progress, cancellationToken);
    }

    private async Task<AgentRunResult> RunCoreAsync(
        AgentRunRequest request,
        bool writable,
        IProgress<AgentRunEvent>? progress,
        CancellationToken cancellationToken)
    {
        var profile = request.Profile;
        if (profile is null || string.IsNullOrWhiteSpace(profile.Executable))
        {
            return new AgentRunResult(
                RuntimeKind.Acp,
                request.Preference.ModelId,
                request.Preference.ReasoningEffort,
                null,
                null,
                AgentRunStatus.Failed,
                false,
                null,
                [],
                "External ACP profile executable is missing.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_runtimeOptions.ExecutionTimeout);

        var fullWorkingDirectory = Path.GetFullPath(request.WorkingDirectory);
        var toolCalls = new List<AgentToolCall>();
        var responseBuffer = new StringBuilder();
        string? deniedDiagnostic = null;
        string? sessionId = null;

        try
        {
            using var process = StartProcess(profile, fullWorkingDirectory, request.CredentialVariable);
            _ = process.StandardError.ReadToEndAsync(CancellationToken.None);
            var rpc = new AcpJsonRpcClient(process.StandardOutput, process.StandardInput);
            await using var rpcLifetime = rpc.ConfigureAwait(false);
            try
            {
                rpc.OnNotification = updateParams =>
                    HandleSessionUpdate(updateParams, responseBuffer, toolCalls, progress);
                rpc.OnPermissionRequest = permissionParams =>
                {
                    var (response, allowed, toolName, target) = AcpPermissionEvaluator.Evaluate(
                        writable,
                        request.AllowedEffects,
                        fullWorkingDirectory,
                        permissionParams);
                    var callStatus = allowed ? AgentRunStatus.Completed : AgentRunStatus.Failed;
                    var call = new AgentToolCall(toolName, target, callStatus);
                    lock (toolCalls)
                    {
                        toolCalls.Add(call);
                    }

                    progress?.Report(new AgentRunEvent(null, call));
                    if (!allowed)
                    {
                        Interlocked.CompareExchange(
                            ref deniedDiagnostic,
                            $"Denied disallowed ACP tool request '{toolName}' ({target}).",
                            null);
                    }

                    return Task.FromResult(response);
                };

                var initResult = await rpc.SendRequestAsync(
                    "initialize",
                    CreateInitializeParams(),
                    AcpJsonContext.Default.JsonRpcRequestInitializeParams,
                    timeout.Token).ConfigureAwait(false);
                var (_, _, supportsMcp, supportsLoadSession) = ParseInitializeResult(initResult);

                var mcpServers = BuildMcpServers(supportsMcp, fullWorkingDirectory);
                if (!string.IsNullOrWhiteSpace(request.ResumeSessionId) && supportsLoadSession)
                {
                    await rpc.SendRequestAsync(
                        "session/load",
                        new AcpProtocolModels.SessionLoadParams(request.ResumeSessionId, fullWorkingDirectory, mcpServers),
                        AcpJsonContext.Default.JsonRpcRequestSessionLoadParams,
                        timeout.Token).ConfigureAwait(false);
                    sessionId = request.ResumeSessionId;
                }
                else
                {
                    var sessionResult = await rpc.SendRequestAsync(
                        "session/new",
                        new AcpProtocolModels.SessionNewParams(fullWorkingDirectory, mcpServers),
                        AcpJsonContext.Default.JsonRpcRequestSessionNewParams,
                        timeout.Token).ConfigureAwait(false);
                    sessionId = ReadString(sessionResult, "sessionId");
                }

                if (string.IsNullOrWhiteSpace(sessionId))
                {
                    return FailedResult(request, null, toolCalls, "ACP agent did not return a sessionId.");
                }

                if (!string.IsNullOrWhiteSpace(request.Preference.ModelId))
                {
                    try
                    {
                        await rpc.SendRequestAsync(
                            "session/set_model",
                            new AcpProtocolModels.SessionSetModelParams(sessionId, request.Preference.ModelId),
                            AcpJsonContext.Default.JsonRpcRequestSessionSetModelParams,
                            timeout.Token).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (IsExecutionFailure(exception))
                    {
                        // Optional method in ACP; continue if agent rejects dynamic model switching.
                    }
                }

                var effectivePrompt = request.OutputSchema is { } schema
                    ? AcpSchemaValidator.BuildPromptWithSchema(request.Prompt, schema)
                    : request.Prompt;

                var promptResult = await rpc.SendRequestAsync(
                    "session/prompt",
                    new AcpProtocolModels.SessionPromptParams(sessionId, [new AcpProtocolModels.PromptBlock("text", effectivePrompt),]),
                    AcpJsonContext.Default.JsonRpcRequestSessionPromptParams,
                    timeout.Token).ConfigureAwait(false);

                var observedDenial = Volatile.Read(ref deniedDiagnostic);
                var stopReason = ReadString(promptResult, "stopReason");
                if (string.Equals(stopReason, "cancelled", StringComparison.OrdinalIgnoreCase))
                {
                    return new AgentRunResult(
                        RuntimeKind.Acp,
                        request.Preference.ModelId,
                        request.Preference.ReasoningEffort,
                        sessionId,
                        null,
                        AgentRunStatus.Canceled,
                        true,
                        responseBuffer.ToString(),
                        SnapshotToolCalls(toolCalls),
                        observedDenial ?? "ACP session was canceled.");
                }

                var finalText = responseBuffer.ToString();
                if (request.OutputSchema is { } requiredSchema)
                {
                    if (!AcpSchemaValidator.TryExtractAndValidateJson(
                        finalText, requiredSchema, out var normalizedJson, out var schemaError))
                    {
                        return FailedResult(request, sessionId, toolCalls, schemaError ?? "Invalid structured output.");
                    }

                    finalText = normalizedJson;
                }

                if (!writable && observedDenial is not null && string.IsNullOrWhiteSpace(finalText))
                {
                    return FailedResult(request, sessionId, toolCalls, observedDenial);
                }

                return new AgentRunResult(
                    RuntimeKind.Acp,
                    request.Preference.ModelId,
                    request.Preference.ReasoningEffort,
                    sessionId,
                    null,
                    AgentRunStatus.Completed,
                    false,
                    finalText,
                    SnapshotToolCalls(toolCalls),
                    observedDenial);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                if (!string.IsNullOrWhiteSpace(sessionId))
                {
                    try
                    {
                        await rpc.SendNotificationAsync(
                            "session/cancel",
                            new AcpProtocolModels.SessionCancelParams(sessionId),
                            AcpJsonContext.Default.JsonRpcNotificationSessionCancelParams,
                            CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (IsExecutionFailure(exception))
                    {
                        // Best-effort cancel notification before process termination.
                    }
                }

                return new AgentRunResult(
                    RuntimeKind.Acp,
                    request.Preference.ModelId,
                    request.Preference.ReasoningEffort,
                    sessionId,
                    null,
                    AgentRunStatus.Canceled,
                    true,
                    responseBuffer.ToString(),
                    SnapshotToolCalls(toolCalls),
                    "ACP execution was canceled.");
            }
            finally
            {
                TerminateProcess(process);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new AgentRunResult(
                RuntimeKind.Acp,
                request.Preference.ModelId,
                request.Preference.ReasoningEffort,
                sessionId,
                null,
                AgentRunStatus.Interrupted,
                true,
                responseBuffer.ToString(),
                SnapshotToolCalls(toolCalls),
                "ACP execution timed out.");
        }
        catch (Exception exception) when (IsMissingExecutable(exception) || IsExecutionFailure(exception))
        {
            return FailedResult(request, sessionId, toolCalls, exception.Message);
        }
    }

    private static void HandleSessionUpdate(
        in JsonElement updateParams,
        StringBuilder responseBuffer,
        List<AgentToolCall> toolCalls,
        IProgress<AgentRunEvent>? progress)
    {
        if (!updateParams.TryGetProperty("update", out var update) || update.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var updateKind = ReadString(update, "sessionUpdate") ?? ReadString(update, "type");
        if (string.Equals(updateKind, "agent_message_chunk", StringComparison.Ordinal))
        {
            var text = ExtractChunkText(update);
            if (!string.IsNullOrEmpty(text))
            {
                responseBuffer.Append(text);
                progress?.Report(new AgentRunEvent(text));
            }
        }
        else if (string.Equals(updateKind, "tool_call", StringComparison.Ordinal))
        {
            var title = ReadString(update, "title") ?? ReadString(update, "kind") ?? "tool";
            var call = new AgentToolCall(title, title, AgentRunStatus.Completed);
            lock (toolCalls)
            {
                toolCalls.Add(call);
            }

            progress?.Report(new AgentRunEvent(null, call));
        }
    }

    private static string? ExtractChunkText(in JsonElement update)
    {
        if (update.TryGetProperty("content", out var content))
        {
            if (content.ValueKind == JsonValueKind.Object)
            {
                return ReadString(content, "text");
            }

            if (content.ValueKind == JsonValueKind.String)
            {
                return content.GetString();
            }
        }

        return ReadString(update, "text");
    }

    private AcpProtocolModels.McpServerStdio[] BuildMcpServers(bool supportsMcp, string workingDirectory)
    {
        if (!supportsMcp)
        {
            return Array.Empty<AcpProtocolModels.McpServerStdio>();
        }

        var passenger = FindPassenger();
        if (string.IsNullOrWhiteSpace(passenger))
        {
            return Array.Empty<AcpProtocolModels.McpServerStdio>();
        }

        return
        [
            new AcpProtocolModels.McpServerStdio(
                "passenger",
                passenger,
                ["mcp", "--workspace", workingDirectory,]),
        ];
    }

    private static AcpProtocolModels.InitializeParams CreateInitializeParams()
    {
        return new(
            PROTOCOL_VERSION,
            new AcpProtocolModels.ClientCapabilities(new AcpProtocolModels.FsCapabilities(false, false), false),
            new AcpProtocolModels.ClientInfo("DevAgents", "1.0.0"));
    }

    private static (string? AgentName, string? AgentVersion, bool SupportsMcp, bool SupportsLoadSession)
        ParseInitializeResult(in JsonElement initResult)
    {
        string? name = null;
        string? version = null;
        if (initResult.ValueKind == JsonValueKind.Object
            && initResult.TryGetProperty("agentInfo", out var agentInfo)
            && agentInfo.ValueKind == JsonValueKind.Object)
        {
            name = ReadString(agentInfo, "name");
            version = ReadString(agentInfo, "version");
        }

        var supportsMcp = false;
        var supportsLoadSession = false;
        if (initResult.ValueKind == JsonValueKind.Object
            && initResult.TryGetProperty("agentCapabilities", out var caps)
            && caps.ValueKind == JsonValueKind.Object)
        {
            if (caps.TryGetProperty("loadSession", out var loadProp) && loadProp.ValueKind == JsonValueKind.True)
            {
                supportsLoadSession = true;
            }

            if (caps.TryGetProperty("mcpCapabilities", out var mcpProp) && mcpProp.ValueKind == JsonValueKind.Object)
            {
                supportsMcp = (mcpProp.TryGetProperty("stdio", out var stdioProp) && stdioProp.ValueKind == JsonValueKind.True)
                    || mcpProp.EnumerateObject().Any(entry => entry.Value.ValueKind == JsonValueKind.True);
            }
        }

        return (name, version, supportsMcp, supportsLoadSession);
    }

    private static List<RuntimeModel> ExtractModels(in JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        JsonElement listElement = default;
        string? currentModelId = null;
        if (element.TryGetProperty("models", out var modelsProp))
        {
            if (modelsProp.ValueKind == JsonValueKind.Object)
            {
                currentModelId = ReadString(modelsProp, "currentModelId");
                if (modelsProp.TryGetProperty("availableModels", out var availableProp)
                    && availableProp.ValueKind == JsonValueKind.Array)
                {
                    listElement = availableProp;
                }
            }
            else if (modelsProp.ValueKind == JsonValueKind.Array)
            {
                listElement = modelsProp;
            }
        }

        if (listElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var models = new List<RuntimeModel>();
        foreach (var item in listElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var id = ReadString(item, "modelId") ?? ReadString(item, "id");
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            var name = ReadString(item, "name") ?? id;
            var isDefault = string.Equals(id, currentModelId, StringComparison.Ordinal);
            models.Add(new RuntimeModel(id, name, [], null, isDefault));
        }

        if (models.Count > 0 && models.All(item => !item.IsDefault))
        {
            models[0] = models[0] with { IsDefault = true, };
        }

        return models;
    }

    private static Process StartProcess(
        RuntimeAccountProfile profile, string workingDirectory, string? credentialVariable)
    {
        var startInfo = new ProcessStartInfo(profile.Executable!)
        {
            WorkingDirectory = Directory.Exists(workingDirectory) ? workingDirectory : Environment.CurrentDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = _utf8NoBom,
            StandardOutputEncoding = _utf8NoBom,
            StandardErrorEncoding = _utf8NoBom,
            CreateNoWindow = true,
        };

        if (profile.Arguments is { Count: > 0, })
        {
            foreach (var arg in profile.Arguments)
            {
                startInfo.ArgumentList.Add(arg);
            }
        }

        foreach (var variable in _scrubbedHostEnvironmentVariables)
        {
            startInfo.Environment.Remove(variable);
        }

        if (!string.IsNullOrWhiteSpace(credentialVariable))
        {
            startInfo.Environment.Remove(credentialVariable);
        }

        return Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Could not start ACP executable '{profile.Executable}'.");
    }

    private static void TerminateProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Process already exited.
        }
    }

    private static AgentRunResult FailedResult(
        AgentRunRequest request, string? sessionId, List<AgentToolCall> toolCalls, string diagnostic)
    {
        return new(
            RuntimeKind.Acp,
            request.Preference.ModelId,
            request.Preference.ReasoningEffort,
            sessionId,
            null,
            AgentRunStatus.Failed,
            false,
            null,
            SnapshotToolCalls(toolCalls),
            diagnostic);
    }

    private static AgentToolCall[] SnapshotToolCalls(List<AgentToolCall> toolCalls)
    {
        lock (toolCalls)
        {
            return toolCalls.ToArray();
        }
    }

    private static string? ReadString(in JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private string? FindPassenger()
    {
        return options.PassengerExecutableOverride ?? tools.FindPassenger();
    }

    private RuntimeSnapshot Unavailable(
        RuntimeConnection state, string diagnostic, RuntimeAccountProfile? profile = null)
    {
        return new(
            Kind,
            state,
            FindPassenger() is not null,
            profile is not null ? $"acp:{profile.Id:N}" : null,
            null,
            ObservationState.Unknown,
            null,
            [],
            new RuntimeUsage(ObservationState.Unknown, null, [], null, false),
            diagnostic,
            profile?.Id,
            profile?.DisplayName,
            profile is not null,
            RuntimeBillingMode.UserManaged,
            RuntimeCapabilities.ExternalAcpDefault);
    }

    private static bool IsMissingExecutable(Exception exception)
    {
        return exception.GetBaseException() is FileNotFoundException or Win32Exception { NativeErrorCode: 2 or 3, };
    }

    private static bool IsExecutionFailure(Exception exception)
    {
        return exception is InvalidOperationException or IOException or Win32Exception
            or UnauthorizedAccessException or TimeoutException or JsonException;
    }
}