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
using DevAgents.Application.Runtimes;

using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Agents;

[Singleton<IAgentRuntime>(Mode = ServiceRegistrationMode.TryAddEnumerable)]
public sealed class AcpAgentRuntime(
    TimeProvider time,
    IOptions<AgentRuntimeOptions>? runtimeOptions = null) : IAgentRuntime
{
    private const int PROTOCOL_VERSION = 1;

    private static readonly Encoding _utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private static readonly string[] _windowsExtensions = [".exe", ".cmd", ".bat",];

    private static readonly string[] _scrubbedHostEnvironmentVariables =
    [
        "GITHUB_TOKEN",
        "GH_TOKEN",
        "GITLAB_TOKEN",
        "DEVAGENTS_GITHUB_TOKEN",
        "DEVAGENTS_GITLAB_TOKEN",
    ];

    private readonly AgentRuntimeOptions _runtimeOptions = runtimeOptions?.Value ?? new();

#pragma warning disable CS0067
    public event EventHandler? CapabilitiesChanged;
#pragma warning restore CS0067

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
            return Unavailable(RuntimeConnection.MissingRuntime, "External ACP command is not configured.", profile);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_runtimeOptions.GeminiProbeTimeout);
        try
        {
            using var process = StartProcess(profile, workingDirectory, credentialVariable);
            var rpc = new AcpJsonRpcClient(process.StandardOutput, process.StandardInput);
            await using var rpcLifetime = rpc.ConfigureAwait(false);
            try
            {
                var initResult = await InitializeAsync(rpc, timeout.Token).ConfigureAwait(false);
                var (agentName, agentVersion, supportsMcp, _) = ParseInitializeResult(initResult);
                var models = ExtractModels(initResult);
                if (models.Count == 0)
                {
                    models = await TryDiscoverSessionModelsAsync(rpc, workingDirectory, initResult, timeout.Token).ConfigureAwait(false);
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

                return new(
                    RuntimeKind.Acp,
                    RuntimeConnection.Connected,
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
        var toolCalls = new List<AgentToolCall>();
        var profile = request.Profile;
        if (profile is null || string.IsNullOrWhiteSpace(profile.Executable))
        {
            return CreateRunResult(
                request, null, AgentRunStatus.Failed, false, null, toolCalls,
                "External ACP profile executable is missing.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_runtimeOptions.ExecutionTimeout);

        var fullWorkingDirectory = Path.GetFullPath(request.WorkingDirectory);
        var responseBuffer = new StringBuilder();
        string? deniedDiagnostic = null;
        string? sessionId = null;
        var supportsClose = false;

        try
        {
            using var process = StartProcess(profile, fullWorkingDirectory, request.CredentialVariable);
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
                    var call = new AgentToolCall(
                        toolName,
                        target,
                        allowed ? AgentRunStatus.Completed : AgentRunStatus.Failed);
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

                var initResult = await InitializeAsync(rpc, timeout.Token).ConfigureAwait(false);
                supportsClose = SupportsSessionMethod(initResult, "close");
                var resumeId = ParseInitializeResult(initResult).SupportsLoadSession && !string.IsNullOrWhiteSpace(request.ResumeSessionId)
                    ? request.ResumeSessionId
                    : null;
                var session = await OpenSessionAsync(rpc, fullWorkingDirectory, resumeId, timeout.Token).ConfigureAwait(false);
                sessionId = resumeId ?? AcpProtocolModels.ReadString(session, "sessionId");
                if (string.IsNullOrWhiteSpace(sessionId))
                {
                    return CreateRunResult(
                        request, null, AgentRunStatus.Failed, false, null, toolCalls,
                        "ACP agent did not return a sessionId.");
                }

                var titled = await TrySetTitleAsync(rpc, initResult, sessionId, request.SessionTitle, timeout.Token)
                    .ConfigureAwait(false);
                await TrySetModelAsync(rpc, sessionId, request.Preference.ModelId, timeout.Token).ConfigureAwait(false);

                var effectivePrompt = request.OutputSchema is { } schema
                    ? AcpSchemaValidator.BuildPromptWithSchema(request.Prompt, schema)
                    : request.Prompt;

                if (!titled && resumeId is null)
                {
                    effectivePrompt = $"{request.SessionTitle}\n\n{effectivePrompt}";
                }

                var promptResult = await rpc.SendRequestAsync(
                    "session/prompt",
                    new AcpProtocolModels.SessionPromptParams(
                        sessionId,
                        [new AcpProtocolModels.PromptBlock("text", effectivePrompt),]),
                    AcpJsonContext.Default.JsonRpcRequestSessionPromptParams,
                    timeout.Token).ConfigureAwait(false);

                var observedDenial = Volatile.Read(ref deniedDiagnostic);
                var stopReason = AcpProtocolModels.ReadString(promptResult, "stopReason");
                if (string.Equals(stopReason, "cancelled", StringComparison.OrdinalIgnoreCase))
                {
                    return CreateRunResult(
                        request, sessionId, AgentRunStatus.Canceled, true, responseBuffer.ToString(), toolCalls,
                        observedDenial ?? "ACP session was canceled.");
                }

                var finalText = responseBuffer.ToString();
                if (request.OutputSchema is { } requiredSchema)
                {
                    if (!AcpSchemaValidator.TryExtractAndValidateJson(
                        finalText, requiredSchema, out var normalizedJson, out var schemaError))
                    {
                        return CreateRunResult(
                            request, sessionId, AgentRunStatus.Failed, false, null, toolCalls,
                            schemaError ?? "Invalid structured output.") with
                        {
                            InvalidStructuredOutput = observedDenial is null,
                        };
                    }

                    finalText = normalizedJson;
                }

                if (!writable && observedDenial is not null && string.IsNullOrWhiteSpace(finalText))
                {
                    return CreateRunResult(
                        request, sessionId, AgentRunStatus.Failed, false, null, toolCalls, observedDenial);
                }

                return CreateRunResult(
                    request, sessionId, AgentRunStatus.Completed, false, finalText, toolCalls, observedDenial);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                await TryCancelSessionAsync(rpc, sessionId).ConfigureAwait(false);
                return CreateRunResult(
                    request, sessionId, AgentRunStatus.Canceled, true, responseBuffer.ToString(), toolCalls,
                    "ACP execution was canceled.");
            }
            finally
            {
                // The next turn uses session/load in a new process. Close releases live resources only.
                try
                {
                    if (supportsClose && !string.IsNullOrWhiteSpace(sessionId))
                    {
                        await TryCloseSessionAsync(rpc, sessionId).ConfigureAwait(false);
                    }
                }
                finally
                {
                    TerminateProcess(process);
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return CreateRunResult(
                request, sessionId, AgentRunStatus.Interrupted, true, responseBuffer.ToString(), toolCalls,
                "ACP execution timed out.");
        }
        catch (Exception exception) when (IsMissingExecutable(exception) || IsExecutionFailure(exception))
        {
            return CreateRunResult(request, sessionId, AgentRunStatus.Failed, false, null, toolCalls, exception.Message);
        }
    }

    private static Task<JsonElement> InitializeAsync(AcpJsonRpcClient rpc, in CancellationToken cancellationToken)
    {
        return rpc.SendRequestAsync(
            "initialize",
            new AcpProtocolModels.InitializeParams(
                PROTOCOL_VERSION,
                new AcpProtocolModels.ClientCapabilities(new AcpProtocolModels.FsCapabilities(false, false), false),
                new AcpProtocolModels.ClientInfo("DevAgents", "1.0.0")),
            AcpJsonContext.Default.JsonRpcRequestInitializeParams,
            cancellationToken);
    }

    private async Task<List<RuntimeModel>> TryDiscoverSessionModelsAsync(
        AcpJsonRpcClient rpc, string workingDirectory, JsonElement initResult, CancellationToken cancellationToken)
    {
        string? sessionId = null;
        try
        {
            var sessionResult = await OpenSessionAsync(rpc, Path.GetFullPath(workingDirectory), null, cancellationToken)
                .ConfigureAwait(false);
            sessionId = AcpProtocolModels.ReadString(sessionResult, "sessionId");
            if (!string.IsNullOrWhiteSpace(sessionId))
            {
                await TrySetTitleAsync(rpc, initResult, sessionId, "[DevAgents] Model discovery", cancellationToken)
                    .ConfigureAwait(false);
            }

            return ExtractModels(sessionResult);
        }
        catch (Exception exception) when (IsExecutionFailure(exception))
        {
            return [];
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(sessionId) && SupportsSessionMethod(initResult, "close"))
            {
                await TryCloseSessionAsync(rpc, sessionId).ConfigureAwait(false);
            }
        }
    }

    private static bool SupportsSessionMethod(in JsonElement initResult, string capability)
    {
        return initResult.ValueKind == JsonValueKind.Object
            && initResult.TryGetProperty("agentCapabilities", out var agent) && agent.ValueKind == JsonValueKind.Object
            && agent.TryGetProperty("sessionCapabilities", out var session) && session.ValueKind == JsonValueKind.Object
            && session.TryGetProperty(capability, out var method) && method.ValueKind == JsonValueKind.Object;
    }

    private async Task<bool> TrySetTitleAsync(
        AcpJsonRpcClient rpc, JsonElement initResult, string sessionId, string title, CancellationToken cancellationToken)
    {
        if (!SupportsSessionMethod(initResult, "title"))
        {
            return false;
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_runtimeOptions.CleanupTimeout);
            await rpc.SendRequestAsync("session/set_title",
                new AcpProtocolModels.SessionTitleParams(sessionId, title),
                AcpJsonContext.Default.JsonRpcRequestSessionTitleParams, timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (IsExecutionFailure(exception) || exception is OperationCanceledException)
        {
            return false;
        }
    }

    private async Task TryCloseSessionAsync(AcpJsonRpcClient rpc, string sessionId)
    {
        try
        {
            using var cleanup = new CancellationTokenSource(_runtimeOptions.CleanupTimeout);
            await rpc.SendRequestAsync("session/close", new AcpProtocolModels.SessionIdParams(sessionId),
                AcpJsonContext.Default.JsonRpcRequestSessionIdParams, cleanup.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsExecutionFailure(exception) || exception is OperationCanceledException)
        {
            // Process termination still releases this connection if the agent cannot acknowledge close.
        }
    }

    private static Task<JsonElement> OpenSessionAsync(
        AcpJsonRpcClient rpc, string fullWorkingDirectory, string? resumeId, in CancellationToken cancellationToken)
    {
        return rpc.SendRequestAsync(
            resumeId is null ? "session/new" : "session/load",
            new AcpProtocolModels.SessionParams(fullWorkingDirectory, resumeId),
            AcpJsonContext.Default.JsonRpcRequestSessionParams,
            cancellationToken);
    }

    private static async Task TrySetModelAsync(
        AcpJsonRpcClient rpc, string sessionId, string? modelId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            return;
        }

        try
        {
            await rpc.SendRequestAsync(
                "session/set_model",
                new AcpProtocolModels.SessionSetModelParams(sessionId, modelId),
                AcpJsonContext.Default.JsonRpcRequestSessionSetModelParams,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsExecutionFailure(exception))
        {
            // Optional method in ACP; continue if agent rejects dynamic model switching.
        }
    }

    private static async Task TryCancelSessionAsync(AcpJsonRpcClient rpc, string? sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return;
        }

        try
        {
            await rpc.SendNotificationAsync(
                "session/cancel",
                new AcpProtocolModels.SessionIdParams(sessionId),
                AcpJsonContext.Default.JsonRpcNotificationSessionIdParams,
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsExecutionFailure(exception))
        {
            // Best-effort cancel notification before process termination.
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

        var updateKind = AcpProtocolModels.ReadString(update, "sessionUpdate")
            ?? AcpProtocolModels.ReadString(update, "type");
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
            var title = AcpProtocolModels.ReadString(update, "title")
                ?? AcpProtocolModels.ReadString(update, "kind")
                ?? "tool";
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
                return AcpProtocolModels.ReadString(content, "text");
            }

            if (content.ValueKind == JsonValueKind.String)
            {
                return content.GetString();
            }
        }

        return AcpProtocolModels.ReadString(update, "text");
    }

    private static (string? AgentName, string? AgentVersion, bool SupportsMcp, bool SupportsLoadSession)
        ParseInitializeResult(in JsonElement initResult)
    {
        if (initResult.ValueKind != JsonValueKind.Object)
        {
            return (null, null, false, false);
        }

        string? name = null;
        string? version = null;
        if (initResult.TryGetProperty("agentInfo", out var agentInfo) && agentInfo.ValueKind == JsonValueKind.Object)
        {
            name = AcpProtocolModels.ReadString(agentInfo, "name");
            version = AcpProtocolModels.ReadString(agentInfo, "version");
        }

        var supportsMcp = false;
        var supportsLoadSession = false;
        if (initResult.TryGetProperty("agentCapabilities", out var caps) && caps.ValueKind == JsonValueKind.Object)
        {
            supportsLoadSession = caps.TryGetProperty("loadSession", out var loadProp)
                && loadProp.ValueKind == JsonValueKind.True;
            if (caps.TryGetProperty("mcpCapabilities", out var mcpProp) && mcpProp.ValueKind == JsonValueKind.Object)
            {
                supportsMcp = mcpProp.EnumerateObject().Any(entry => entry.Value.ValueKind == JsonValueKind.True);
            }
        }

        return (name, version, supportsMcp, supportsLoadSession);
    }

    private static List<RuntimeModel> ExtractModels(in JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty("models", out var modelsProp))
        {
            return [];
        }

        string? currentModelId = null;
        var listElement = default(JsonElement);
        if (modelsProp.ValueKind == JsonValueKind.Object)
        {
            currentModelId = AcpProtocolModels.ReadString(modelsProp, "currentModelId");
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

        if (listElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var models = new List<RuntimeModel>();
        foreach (var item in listElement.EnumerateArray())
        {
            var id = AcpProtocolModels.ReadString(item, "modelId") ?? AcpProtocolModels.ReadString(item, "id");
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            var name = AcpProtocolModels.ReadString(item, "name") ?? id;
            models.Add(new RuntimeModel(id, name, [], null, string.Equals(id, currentModelId, StringComparison.Ordinal)));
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
        var resolvedExecutable = ResolveExecutable(profile.Executable!);
        var startInfo = new ProcessStartInfo(resolvedExecutable)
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

        var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Could not start ACP executable '{profile.Executable}'.");
        _ = process.StandardError.ReadToEndAsync(CancellationToken.None);
        return process;
    }

    private static void TerminateProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(1000);
            }
        }
        catch (InvalidOperationException)
        {
            // Process already exited.
        }
    }

    private static AgentRunResult CreateRunResult(
        AgentRunRequest request,
        string? sessionId,
        AgentRunStatus status,
        bool isPartial,
        string? finalResponse,
        List<AgentToolCall> toolCalls,
        string? diagnostic)
    {
        AgentToolCall[] snapshot;
        lock (toolCalls)
        {
            snapshot = toolCalls.ToArray();
        }

        return new(
            RuntimeKind.Acp,
            request.Preference.ModelId,
            request.Preference.ReasoningEffort,
            sessionId,
            null,
            status,
            isPartial,
            finalResponse,
            snapshot,
            diagnostic);
    }

    internal static string ResolveExecutable(string executable, string? pathOverride = null)
    {
        var trimmed = executable.Trim();
        if (Path.IsPathFullyQualified(trimmed))
        {
            if (File.Exists(trimmed))
            {
                return trimmed;
            }

            if (OperatingSystem.IsWindows() && !Path.HasExtension(trimmed))
            {
                foreach (var ext in _windowsExtensions)
                {
                    var candidate = trimmed + ext;
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }

            throw new FileNotFoundException($"ACP executable '{trimmed}' was not found.", trimmed);
        }

        string[] names = OperatingSystem.IsWindows() && !Path.HasExtension(trimmed)
            ? [trimmed, $"{trimmed}.exe", $"{trimmed}.cmd", $"{trimmed}.bat",]
            : [trimmed,];

        foreach (var directory in GetSearchDirectories(pathOverride))
        {
            foreach (var name in names)
            {
                var candidate = Path.Combine(directory, name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return trimmed;
    }

    private static List<string> GetSearchDirectories(string? pathOverride)
    {
        var directories = new List<string>();
        var path = pathOverride ?? Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(path))
        {
            foreach (var entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var dir = entry.Trim().Trim('"');
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    directories.Add(dir);
                }
            }
        }

        if (!OperatingSystem.IsWindows() || pathOverride is not null)
        {
            return directories;
        }

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(appData))
        {
            directories.Add(Path.Combine(appData, "npm"));
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            directories.Add(Path.Combine(localAppData, "npm"));
        }

        return directories;
    }

    private RuntimeSnapshot Unavailable(
        RuntimeConnection state, string diagnostic, RuntimeAccountProfile? profile = null)
    {
        return new(
            Kind,
            state,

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