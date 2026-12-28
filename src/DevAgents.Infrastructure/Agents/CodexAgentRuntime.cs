// -----------------------------------------------------------------------
// <copyright file="CodexAgentRuntime.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.EngineeringTools;
using DevAgents.Application.Runtimes;
using DevAgents.Infrastructure.EngineeringTools;

using JKToolKit.CodexSDK.AppServer;
using JKToolKit.CodexSDK.AppServer.Notifications;
using JKToolKit.CodexSDK.AppServer.Notifications.V2AdditionalNotifications;
using JKToolKit.CodexSDK.AppServer.ThreadRead;
using JKToolKit.CodexSDK.Exec;
using JKToolKit.CodexSDK.Models;

using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Agents;

[Singleton<IAgentRuntime>(Mode = ServiceRegistrationMode.TryAddEnumerable)]
public sealed class CodexAgentRuntime(
    CodexRuntimeOptions options,
    TimeProvider time,
    IEngineeringToolLocator tools,
    IOptions<AgentRuntimeOptions>? runtimeOptions = null) : IAgentRuntime
{
    private const string PROVIDER = "openai";

    private readonly AgentRuntimeOptions _runtimeOptions = runtimeOptions?.Value ?? new();

    public event EventHandler? CapabilitiesChanged;

    public RuntimeKind Kind
    {
        get
        {
            return RuntimeKind.Codex;
        }
    }

    public Task<RuntimeSnapshot> InspectAsync(
        string workingDirectory, string? credentialVariable, CancellationToken cancellationToken)
    {
        return InspectAsync(workingDirectory, credentialVariable, null, cancellationToken);
    }

    public async Task<RuntimeSnapshot> InspectAsync(
        string workingDirectory, string? credentialVariable, string? profileDirectory, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_runtimeOptions.CodexProbeTimeout);
        try
        {
            var codex = await StartAsync(workingDirectory, timeout.Token, credentialVariable, profileDirectory)
                .ConfigureAwait(false);
            await using var lifetime = codex.ConfigureAwait(false);
            return await ReadSnapshotAsync(codex, workingDirectory, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsMissingExecutable(exception))
        {
            return Unavailable(RuntimeConnection.MissingRuntime,
                "Codex executable was not found. Install Codex or configure its executable, then refresh.");
        }
        catch (Exception exception) when (IsConnectionFailure(exception))
        {
            return Unavailable(RuntimeConnection.Failed, "Codex connection failed. Check the installed runtime and try again.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Unavailable(RuntimeConnection.Failed, "Codex connection timed out.");
        }
    }

    public Task<RuntimeSnapshot> SignInAsync(IProgress<Uri> browser, CancellationToken cancellationToken)
    {
        return SignInAsync(browser, null, cancellationToken);
    }

    public async Task<RuntimeSnapshot> SignInAsync(
        IProgress<Uri> browser, string? profileDirectory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(browser);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_runtimeOptions.StandardTimeout);
        try
        {
            var codex = await StartAsync(Environment.CurrentDirectory, timeout.Token, profileDirectory: profileDirectory)
                .ConfigureAwait(false);
            await using var lifetime = codex.ConfigureAwait(false);
            await SignInNativeAsync(codex, browser, _runtimeOptions.CleanupTimeout, timeout.Token).ConfigureAwait(false);
            return await ReadSnapshotAsync(codex, Environment.CurrentDirectory, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsMissingExecutable(exception))
        {
            return Unavailable(RuntimeConnection.MissingRuntime,
                "Codex executable was not found. Install Codex or configure its executable, then refresh.");
        }
        catch (Exception exception) when (IsConnectionFailure(exception))
        {
            return Unavailable(RuntimeConnection.Failed, "Codex sign-in failed. Retry the native browser flow.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Unavailable(RuntimeConnection.Failed, "Codex sign-in timed out.");
        }
    }

    private static async Task SignInNativeAsync(
        CodexAppServerClient codex, IProgress<Uri> browser, TimeSpan cleanupTimeout, CancellationToken cancellationToken)
    {
        var result = await codex.StartAccountLoginAsync(new AccountLoginStartOptions.ChatGptBrowser(), cancellationToken)
            .ConfigureAwait(false);
        if (result is not AccountLoginStartResult.ChatGptBrowser login
            || !Uri.TryCreate(login.AuthUrl, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !(uri.Host == "chatgpt.com" || uri.Host == "openai.com"
                || uri.Host.EndsWith(".openai.com", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("The runtime did not return an official browser sign-in.");
        }

        var completed = false;
        try
        {
            browser.Report(uri);
            await foreach (var notification in codex.Notifications(cancellationToken).ConfigureAwait(false))
            {
                if (notification is not AccountLoginCompletedNotification attempt || attempt.LoginId != login.LoginId)
                {
                    continue;
                }

                completed = true;
                if (!attempt.Success)
                {
                    throw new InvalidOperationException("Native ChatGPT sign-in failed.");
                }

                return;
            }

            throw new InvalidOperationException("The native sign-in ended without confirmation.");
        }
        finally
        {
            if (!completed)
            {
                using var cleanup = new CancellationTokenSource(cleanupTimeout);
                try
                {
                    await codex.CancelAccountLoginAsync(login.LoginId, cleanup.Token).ConfigureAwait(false);
                }
                catch (Exception exception) when (IsConnectionFailure(exception) || exception is OperationCanceledException)
                {
                    // Disposal terminates the isolated native login process if cancellation could not be delivered.
                }
            }
        }
    }

    public Task<AgentRunResult> RunReadOnlyAsync(
        AgentRunRequest request, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RunCoreAsync(request, progress, writable: false, cancellationToken);
    }

    public Task<AgentRunResult> RunWritableAsync(
        AgentRunRequest request, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        const AgentEffect writeEffects = AgentEffect.WriteWorktreeTests
            | AgentEffect.WriteWorktreeCode
            | AgentEffect.RunVerificationScript;
        if ((request.AllowedEffects & writeEffects) == 0)
        {
            throw new InvalidOperationException("Writable Codex execution requires worktree write or verification effects.");
        }

        return RunCoreAsync(request, progress, writable: true, cancellationToken);
    }

    public Task<bool> IsSessionArchivedAsync(
        string sessionId, string workingDirectory, string? profileDirectory, CancellationToken cancellationToken)
    {
        return Task.FromResult(IsSessionArchivedInHome(sessionId, profileDirectory));
    }

    internal static bool IsSessionArchivedInHome(string sessionId, string? profileDirectory)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return false;
        }

        var trimmed = sessionId.Trim();
        if (trimmed.IndexOfAny(['/', '\\', '*', '?',]) >= 0)
        {
            return false;
        }

        var codexHome = !string.IsNullOrWhiteSpace(profileDirectory)
            ? profileDirectory
            : Environment.GetEnvironmentVariable("CODEX_HOME");
        if (string.IsNullOrWhiteSpace(codexHome))
        {
            codexHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        }

        var archivedDir = Path.Combine(codexHome, "archived_sessions");
        if (!Directory.Exists(archivedDir))
        {
            return false;
        }

        try
        {
            return Directory.EnumerateFiles(archivedDir, $"*-{trimmed}.jsonl", SearchOption.TopDirectoryOnly).Any();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public async Task ArchiveSessionAsync(
        string sessionId, string workingDirectory, string? profileDirectory, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sessionId)
            || await IsSessionArchivedAsync(sessionId, workingDirectory, profileDirectory, cancellationToken)
                .ConfigureAwait(false))
        {
            return;
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_runtimeOptions.CleanupTimeout);
            var codex = await StartAsync(workingDirectory, timeout.Token, profileDirectory: profileDirectory)
                .ConfigureAwait(false);
            await using var lifetime = codex.ConfigureAwait(false);
            await TryArchiveThreadAsync(codex, sessionId, _runtimeOptions.CleanupTimeout).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsMissingExecutable(exception) || IsArchiveCleanupFailure(exception))
        {
            // Best-effort archive cleanup.
        }
    }

    private async Task<AgentRunResult> RunCoreAsync(
        AgentRunRequest request, IProgress<AgentRunEvent>? progress, bool writable, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var activeThreadId = request.ResumeSessionId;
        var attempt = 0;
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var currentRequest = string.Equals(activeThreadId, request.ResumeSessionId, StringComparison.Ordinal)
                    ? request
                    : request with { ResumeSessionId = activeThreadId, };
                try
                {
                    var result = await ExecuteAsync(
                        currentRequest,
                        progress,
                        writable,
                        threadId => activeThreadId = threadId,
                        cancellationToken).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(result.SessionId))
                    {
                        activeThreadId = result.SessionId;
                    }

                    if (result.Status != AgentRunStatus.Failed
                        || !IsTransientDisconnectDiagnostic(result.Diagnostic))
                    {
                        return result;
                    }
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested
                    && IsTransientDisconnect(exception))
                {
                    // Transient disconnect; reconnect below with backoff.
                }
                catch (Exception exception) when (IsConnectionFailure(exception))
                {
                    return new AgentRunResult(Kind, request.Preference.ModelId, request.Preference.ReasoningEffort, activeThreadId, null,
                        AgentRunStatus.Failed, true, null, [], "Codex execution failed. Check the runtime and subscription state.");
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    return new AgentRunResult(Kind, request.Preference.ModelId, request.Preference.ReasoningEffort, activeThreadId, null,
                        AgentRunStatus.Interrupted, true, null, [], "The runtime was interrupted.");
                }

                await AgentRuntimeReconnectPolicy.WaitBeforeReconnectAsync(attempt++, time, progress, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            CapabilitiesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal static bool IsTransientDisconnect(Exception exception)
    {
        return AgentRuntimeReconnectPolicy.IsTransientDisconnect(
            exception, IsMissingExecutable, static ex => ex is CodexAppServerDisconnectedException);
    }

    internal static bool IsTransientDisconnectDiagnostic(string? diagnostic)
    {
        return AgentRuntimeReconnectPolicy.IsTransientDisconnectDiagnostic(diagnostic);
    }

    private async Task<RuntimeSnapshot> ReadSnapshotAsync(
        CodexAppServerClient codex, string directory, CancellationToken cancellationToken)
    {
        var account = await codex.ReadAccountAsync(cancellationToken).ConfigureAwait(false);
        if (account.AccountInfo is not CodexChatGptAccountInfo chatGpt)
        {
            return account.AccountInfo is null
                ? Unavailable(RuntimeConnection.SignInRequired, "Sign in with ChatGPT to use the subscription.")
                : Unavailable(RuntimeConnection.UnsupportedAuthentication, "ChatGPT subscription authentication is required.");
        }

        if (!await IsOfficialProviderAsync(codex, directory, cancellationToken).ConfigureAwait(false))
        {
            return Unavailable(RuntimeConnection.UnsupportedAuthentication,
                "The effective Codex provider is not the official OpenAI route.");
        }

        var models = await ReadModelsAsync(codex, cancellationToken).ConfigureAwait(false);
        var usage = UnknownUsage();
        string? accountId = null;
        try
        {
            var limits = await codex.ReadAccountRateLimitsAsync(new AccountRateLimitsReadOptions()
            {
                SupportsLunaReserve = false,
                ExcludeResetCreditDetails = true,
            }, cancellationToken).ConfigureAwait(false);
            usage = CodexUsageMapping.Map(limits, time.GetUtcNow());
            accountId = limits.AccountId;
        }
        catch (Exception exception) when (IsConnectionFailure(exception))
        {
            // Quota availability is independent of authentication and model discovery.
        }

        var accountName = string.IsNullOrWhiteSpace(chatGpt.Email) ? null : chatGpt.Email.Trim();
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{chatGpt.Email}\n{accountId}")));
        return new RuntimeSnapshot(Kind, RuntimeConnection.Connected, FindPassenger() is not null, key, chatGpt.PlanType.Value,
            models is null ? ObservationState.Unknown : ObservationState.Current, models is null ? null : time.GetUtcNow(),
            models ?? [], usage, models is null ? "Model catalog is unavailable." : null, AccountName: accountName);
    }

    private static async Task<bool> IsOfficialProviderAsync(
        CodexAppServerClient codex, string directory, CancellationToken cancellationToken)
    {
        var config = await codex.ReadConfigAsync(new ConfigReadOptions() { Cwd = directory, }, cancellationToken).ConfigureAwait(false);
        if (config.Config.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (config.Config.TryGetProperty("model_provider", out var provider) && provider.ValueKind != JsonValueKind.Null
            && (provider.ValueKind != JsonValueKind.String || provider.GetString() != PROVIDER))
        {
            return false;
        }

        return !config.Config.TryGetProperty("openai_base_url", out var endpoint) || endpoint.ValueKind == JsonValueKind.Null;
    }

    private static async Task<IReadOnlyList<RuntimeModel>?> ReadModelsAsync(CodexAppServerClient codex, CancellationToken cancellationToken)
    {
        try
        {
            var models = new Dictionary<string, RuntimeModel>(StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            string? cursor = null;
            do
            {
                var page = await codex.ListModelsAsync(new ModelListOptions() { Cursor = cursor, IncludeHidden = false, },
                    cancellationToken)
                    .ConfigureAwait(false);
                foreach (var model in page.Data.Where(model => !model.Hidden && !string.IsNullOrWhiteSpace(model.Model)))
                {
                    models[model.Model] = new(model.Model, model.DisplayName,
                        model.SupportedReasoningEfforts.Select(effort => effort.ReasoningEffort).ToArray(),
                        model.DefaultReasoningEffort, model.IsDefault);
                }

                cursor = page.NextCursor;
                if (cursor is not null && !visited.Add(cursor))
                {
                    return null;
                }
            }
            while (!string.IsNullOrEmpty(cursor));

            return models.Values.ToArray();
        }
        catch (Exception exception) when (IsConnectionFailure(exception))
        {
            return null;
        }
    }

    private async Task<AgentRunResult> ExecuteAsync(
        AgentRunRequest request,
        IProgress<AgentRunEvent>? progress,
        bool writable,
        Action<string> onThreadStarted,
        CancellationToken cancellationToken)
    {
        var includePassenger = (request.AllowedEffects & AgentEffect.InspectSemanticCode) != 0;
        var passenger = includePassenger
            ? (FindPassenger() ?? throw new InvalidOperationException("Passenger is required."))
            : null;
        var codex = await StartAsync(
                request.WorkingDirectory, cancellationToken, request.CredentialVariable, request.ProfileDirectory)
            .ConfigureAwait(false);
        await using var codexLifetime = codex.ConfigureAwait(false);
        var snapshot = await ReadSnapshotAsync(codex, request.WorkingDirectory, cancellationToken).ConfigureAwait(false);
        var error = RuntimeDispatchPolicy.Evaluate(snapshot, request.Preference, request.IsInteractive);
        if (snapshot.AccountKey != request.AccountKey || error is not null)
        {
            return new AgentRunResult(Kind, request.Preference.ModelId, request.Preference.ReasoningEffort, null, null,
                AgentRunStatus.Failed, true, null, [], error ?? "The runtime account changed before dispatch.");
        }

        JsonElement? mcpConfig = null;
        if (includePassenger && passenger is not null)
        {
            var enabledTools = new List<string>()
            {
                "workspace", "editor_text", "find_in_files", "find_symbol", "symbol_info", "definition",
                "usages", "outline", "hierarchy", "diagnostics", "dependencies", "clones",
            };
            if (writable && (request.AllowedEffects & (AgentEffect.WriteWorktreeCode | AgentEffect.WriteWorktreeTests)) != 0)
            {
                enabledTools.AddRange(["edit", "format", "refactor", "rename", "replace_in_files", "apply_code_action",]);
            }

            mcpConfig = new CodexConfigOverridesBuilder().SetMcpServerStdio(
                name: "passenger", command: passenger,
                args: ["--mcp", PassengerInstallation.SelectWorkspace(request.WorkingDirectory),],
                required: true,
                enabledTools: enabledTools.ToArray()).Build();
        }

        var developerInstructions = (writable, includePassenger) switch
        {
            (true, true) => "Work strictly inside the isolated Task worktree. Use Passenger MCP for C# semantic navigation and edits.",
            (true, false) => "Work strictly inside the isolated Task worktree.",
            (false, true) => "Use Passenger MCP for read-only repository inspection and C# semantic navigation.",
            (false, false) => "Read-only repository inspection stage. Do not modify files.",
        };
        var threadModel = request.Preference.ModelId is { } model ? (CodexModel?)CodexModel.Parse(model) : null;
        var sandbox = writable ? CodexSandboxMode.WorkspaceWrite : CodexSandboxMode.ReadOnly;

        CodexThread? resumedThread = null;
        if (!string.IsNullOrWhiteSpace(request.ResumeSessionId))
        {
            try
            {
                resumedThread = await codex.ResumeThreadAsync(new ThreadResumeOptions()
                {
                    ThreadId = request.ResumeSessionId,
                    Model = threadModel,
                    ModelProvider = PROVIDER,
                    Cwd = request.WorkingDirectory,
                    ApprovalPolicy = CodexApprovalPolicy.Never,
                    Sandbox = sandbox,
                    Config = mcpConfig,
                    DeveloperInstructions = developerInstructions,
                }, cancellationToken).ConfigureAwait(false);
            }
            catch (CodexAppServerRequestFailedException)
            {
                resumedThread = null;
            }
        }

        var thread = resumedThread ?? await codex.StartThreadAsync(new ThreadStartOptions()
        {
            Model = threadModel,
            ModelProvider = PROVIDER,
            Cwd = request.WorkingDirectory,
            ApprovalPolicy = CodexApprovalPolicy.Never,
            Sandbox = sandbox,
            Config = mcpConfig,
            DeveloperInstructions = developerInstructions,
        }, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(thread.Id))
        {
            onThreadStarted(thread.Id);
        }

        if (thread.Thread.ModelProvider is { } actualProvider && actualProvider != PROVIDER)
        {
            return new AgentRunResult(Kind, request.Preference.ModelId, request.Preference.ReasoningEffort, thread.Id, null,
                AgentRunStatus.Failed, true, null, [], "The native thread selected an unexpected model provider.");
        }

        if (request.Preference.ModelId is { } configuredModel && thread.Thread.Model is { } actualModel && actualModel != configuredModel)
        {
            return new AgentRunResult(Kind, actualModel, request.Preference.ReasoningEffort, thread.Id, null,
                AgentRunStatus.Failed, true, null, [], "The native thread selected a different model.");
        }

        // Revalidate the same native process immediately before the turn; thread setup can change effective configuration.
        var final = await ReadSnapshotAsync(codex, request.WorkingDirectory, cancellationToken).ConfigureAwait(false);
        error = RuntimeDispatchPolicy.Evaluate(final, request.Preference, request.IsInteractive);
        if (final.AccountKey != request.AccountKey || error is not null)
        {
            return new AgentRunResult(Kind, request.Preference.ModelId, request.Preference.ReasoningEffort, thread.Id, null,
                AgentRunStatus.Failed, true, null, [], error ?? "The runtime account changed before dispatch.");
        }

        using var execution = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var observedCalls = new ConcurrentQueue<(string? Id, AgentToolCall Call)>();
        var tokenUsageBox = new AtomicTokenUsageBox();
        var turnObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observer = ObserveNativeChangesAsync(
            codex, thread.Id, request, observedCalls, tokenUsageBox, turnObserved, execution.Cancel, execution.Token);
        try
        {
            return await ExecuteTurnAsync(
                codex, thread, request, progress, observedCalls, tokenUsageBox, turnObserved, execution.Token)
                .ConfigureAwait(false);
        }
        finally
        {
            await execution.CancelAsync().ConfigureAwait(false);
            await observer.ConfigureAwait(false);
            if (request.ArchiveSessionAfterCompletion && !string.IsNullOrWhiteSpace(thread.Id))
            {
                await TryArchiveThreadAsync(codex, thread.Id, _runtimeOptions.CleanupTimeout).ConfigureAwait(false);
            }
        }
    }

    private async Task ObserveNativeChangesAsync(
        CodexAppServerClient codex,
        string threadId,
        AgentRunRequest request,
        ConcurrentQueue<(string? Id, AgentToolCall Call)> observedCalls,
        AtomicTokenUsageBox tokenUsageBox,
        TaskCompletionSource turnObserved,
        Action cancel,
        CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var notification in codex.Notifications(cancellationToken).ConfigureAwait(false))
            {
                if (notification is AccountRateLimitsUpdatedNotification update)
                {
                    CapabilitiesChanged?.Invoke(this, EventArgs.Empty);
                    if (!request.Preference.AllowCreditsOverage && CodexUsageMapping.ShouldInterruptIncludedOnlyRun(update.RateLimits))
                    {
                        cancel();
                        return;
                    }
                }
                else if (notification is AccountUpdatedNotification accountUpdate)
                {
                    CapabilitiesChanged?.Invoke(this, EventArgs.Empty);
                    if (!string.Equals(accountUpdate.AuthModeValue, "chatgpt", StringComparison.OrdinalIgnoreCase))
                    {
                        cancel();
                        return;
                    }

                    var refreshed = await ReadSnapshotAsync(codex, request.WorkingDirectory, cancellationToken)
                        .ConfigureAwait(false);
                    if (refreshed.AccountKey != request.AccountKey
                        || RuntimeDispatchPolicy.Evaluate(refreshed, request.Preference, request.IsInteractive) is not null)
                    {
                        // Account changes invalidate the account-specific execution authority.
                        cancel();
                        return;
                    }
                }
                else if (notification is ItemCompletedNotification completed
                    && string.Equals(completed.ThreadId, threadId, StringComparison.Ordinal)
                    && TryReadMcpToolCall(completed, out var callId, out var toolCall))
                {
                    observedCalls.Enqueue((callId, toolCall));
                }
                else if (notification is ThreadTokenUsageUpdatedNotification tokenUsage
                    && string.Equals(tokenUsage.ThreadId, threadId, StringComparison.Ordinal)
                    && TryParseTokenUsage(tokenUsage.TokenUsage, out var parsedUsage))
                {
                    tokenUsageBox.Update(parsedUsage);
                }
                else if (notification is TurnCompletedNotification completedTurn
                    && string.Equals(completedTurn.ThreadId, threadId, StringComparison.Ordinal))
                {
                    turnObserved.TrySetResult();
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The native turn has settled or its authority was invalidated.
        }
        catch (Exception exception) when (IsConnectionFailure(exception))
        {
            cancel();
        }
        finally
        {
            turnObserved.TrySetResult();
        }
    }

    private async Task<AgentRunResult> ExecuteTurnAsync(
        CodexAppServerClient codex,
        CodexThread thread,
        AgentRunRequest request,
        IProgress<AgentRunEvent>? progress,
        ConcurrentQueue<(string? Id, AgentToolCall Call)> observedCalls,
        AtomicTokenUsageBox tokenUsageBox,
        TaskCompletionSource turnObserved,
        CancellationToken cancellationToken)
    {
        var turn = await codex.StartTurnAsync(thread.Id, new TurnStartOptions()
        {
            Input = [TurnInputItem.Text(request.Prompt),],
            OutputSchema = request.OutputSchema,
            Model = request.Preference.ModelId is { } model ? (CodexModel?)CodexModel.Parse(model) : null,
            Effort = request.Preference.ReasoningEffort is { } effort ? (CodexReasoningEffort?)CodexReasoningEffort.Parse(effort) : null,
        }, cancellationToken).ConfigureAwait(false);
        await using var turnLifetime = turn.ConfigureAwait(false);
        string? modelId = thread.Thread.Model ?? request.Preference.ModelId;
        var changed = false;
        var usageLimited = false;
        string? streamErrorMessage = null;
        await foreach (var notification in turn.Events(cancellationToken).ConfigureAwait(false))
        {
            if (notification is AgentMessageDeltaNotification delta)
            {
                progress?.Report(new AgentRunEvent(delta.Delta));
            }
            else if (notification is ErrorNotification { WillRetry: false, } failure)
            {
                usageLimited |= IsUsageLimit(failure.Error);
                streamErrorMessage ??= ExtractErrorDiagnostic(failure.Error);
            }
            else if (notification is ModelReroutedNotification rerouted)
            {
                modelId = rerouted.ToModel;
                if (request.Preference.ModelId is not null && request.Preference.ModelId != modelId)
                {
                    changed = true;
                    await turn.InterruptAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }

        var result = await turn.RunAsync(cancellationToken).ConfigureAwait(false);
        using var drain = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        drain.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await turnObserved.Task.WaitAsync(drain.Token).ConfigureAwait(false);

            // The SDK can deliver turn/completed ahead of item/completed. Summary results omit those items.
            // Let the observer drain late tool calls within the existing deadline.
            if (result.TerminalTurn.ValueKind == JsonValueKind.Object && ReadJsonString(result.TerminalTurn, "itemsView") == "summary")
            {
                int count;
                do
                {
                    count = observedCalls.Count;
                    await Task.Delay(TimeSpan.FromMilliseconds(100), drain.Token).ConfigureAwait(false);
                }
                while (count != observedCalls.Count);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Proceed with any tool calls already captured on the result or observer queue.
        }

        var calls = CollectToolCalls(observedCalls, result.Items);

        usageLimited |= result.Error is { } error && IsUsageLimit(error);
        var status = usageLimited ? AgentRunStatus.UsageLimited : MapStatus(result.Status);
        var diagnostic = result.Status == "completed"
            ? null
            : (result.Error is { } resultError ? ExtractErrorDiagnostic(resultError) : null)
                ?? streamErrorMessage
                ?? "The native run did not complete successfully.";
        if (usageLimited)
        {
            diagnostic = "The native runtime reached a usage limit. Wait for confirmed recovery.";
        }

        if (changed)
        {
            diagnostic = "The runtime changed the explicitly selected model.";
        }

        return new AgentRunResult(Kind, modelId, request.Preference.ReasoningEffort ?? thread.Thread.ReasoningEffort?.Value,
            result.ThreadId, result.TurnId, changed ? AgentRunStatus.Failed : status, result.IsPartial || changed,
            result.FinalResponse, calls, diagnostic, tokenUsageBox.Current);
    }

    private static AgentToolCall[] CollectToolCalls(
        ConcurrentQueue<(string? Id, AgentToolCall Call)> observedCalls,
        IReadOnlyList<CodexThreadItem> items)
    {
        var observedIds = new HashSet<string>(StringComparer.Ordinal);
        var calls = new List<AgentToolCall>();
        while (observedCalls.TryDequeue(out var entry))
        {
            if (entry.Id is null || observedIds.Add(entry.Id))
            {
                calls.Add(entry.Call);
            }
        }

        foreach (var call in items.OfType<CodexThreadItemMcpToolCall>())
        {
            if (string.IsNullOrEmpty(call.Id) || observedIds.Add(call.Id))
            {
                calls.Add(new AgentToolCall(call.Server, call.Tool,
                    call.Status == CodexMcpToolCallStatus.Completed ? AgentRunStatus.Completed : AgentRunStatus.Failed));
            }
        }

        return calls.ToArray();
    }

    private static bool TryReadMcpToolCall(
        ItemCompletedNotification completed, out string? callId, out AgentToolCall toolCall)
    {
        callId = string.IsNullOrWhiteSpace(completed.ItemId) ? null : completed.ItemId;
        toolCall = default!;
        var item = completed.Item;
        if (!string.Equals(completed.ItemType, "mcpToolCall", StringComparison.Ordinal)
            || item.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        callId ??= ReadJsonString(item, "id");
        var server = ReadJsonString(item, "server");
        var tool = ReadJsonString(item, "tool");
        if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(tool))
        {
            return false;
        }

        var status = string.Equals(ReadJsonString(item, "status"), "completed", StringComparison.OrdinalIgnoreCase)
            ? AgentRunStatus.Completed
            : AgentRunStatus.Failed;
        toolCall = new(server, tool, status);
        return true;
    }

    private static string? ReadJsonString(in JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    internal static string? ExtractErrorDiagnostic(in JsonElement error)
    {
        if (error.ValueKind == JsonValueKind.String)
        {
            var text = error.GetString();
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }

        if (error.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var message = ReadJsonString(error, "message");
        var details = ReadJsonString(error, "additionalDetails") ?? ReadJsonString(error, "additional_details");
        if (!string.IsNullOrWhiteSpace(message) && !string.IsNullOrWhiteSpace(details)
            && !string.Equals(message.Trim(), details.Trim(), StringComparison.Ordinal))
        {
            return $"{message.Trim()} ({details.Trim()})";
        }

        if (!string.IsNullOrWhiteSpace(message))
        {
            return message.Trim();
        }

        if (!string.IsNullOrWhiteSpace(details))
        {
            return details.Trim();
        }

        var raw = error.GetRawText();
        return string.IsNullOrWhiteSpace(raw) ? null : raw;
    }

    internal static bool TryParseTokenUsage(in JsonElement element, out AgentTokenUsage usage)
    {
        usage = default!;
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var container = element.TryGetProperty("total", out var totalObj) && totalObj.ValueKind == JsonValueKind.Object
            ? totalObj
            : element;
        var input = ReadJsonLong(container, "inputTokens", "input_tokens");
        var cached = ReadJsonLong(container, "cachedInputTokens", "cached_input_tokens");
        var output = ReadJsonLong(container, "outputTokens", "output_tokens");
        var thinking = ReadJsonLong(container, "reasoningOutputTokens", "reasoning_output_tokens", "thinkingTokens", "thinking_tokens");
        var total = ReadJsonLong(container, "totalTokens", "total_tokens");
        if (input is null && cached is null && output is null && thinking is null && total is null)
        {
            return false;
        }

        usage = new(input, output, thinking, cached, total);
        return true;
    }

    private static long? ReadJsonLong(in JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var val))
            {
                return val;
            }
        }

        return null;
    }

    private static async Task TryArchiveThreadAsync(CodexAppServerClient codex, string threadId, TimeSpan cleanupTimeout)
    {
        try
        {
            using var cleanup = new CancellationTokenSource(cleanupTimeout);
            try
            {
                await codex.ArchiveThreadAsync(threadId, cleanup.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (IsActiveWriterArchiveError(exception))
            {
                await Task.Delay(250, cleanup.Token).ConfigureAwait(false);
                await codex.ArchiveThreadAsync(threadId, cleanup.Token).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (IsArchiveCleanupFailure(exception))
        {
            // Best-effort archival should never fail a completed stage or crash UI cleanup.
        }
    }

    private static bool IsActiveWriterArchiveError(Exception exception)
    {
        return string.Equals(exception.GetType().Name, "JsonRpcRemoteException", StringComparison.Ordinal)
            && exception.Message.Contains("active writer", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsArchiveCleanupFailure(Exception exception)
    {
        return IsConnectionFailure(exception)
            || exception is OperationCanceledException or InvalidOperationException
            || string.Equals(exception.GetType().Name, "JsonRpcRemoteException", StringComparison.Ordinal);
    }

    private sealed class AtomicTokenUsageBox
    {
        private AgentTokenUsage? _current;

        public AgentTokenUsage? Current
        {
            get
            {
                return Volatile.Read(ref _current);
            }
        }

        public void Update(AgentTokenUsage value)
        {
            Volatile.Write(ref _current, value);
        }
    }

    private static bool IsUsageLimit(in JsonElement error)
    {
        return error.ValueKind == JsonValueKind.Object && error.TryGetProperty("codexErrorInfo", out var info)
            && info.ValueKind == JsonValueKind.String && info.GetString() == "usageLimitExceeded";
    }

    private static AgentRunStatus MapStatus(string? status)
    {
        return status switch
        {
            "completed" => AgentRunStatus.Completed,
            "failed" => AgentRunStatus.Failed,
            "cancelled" or "canceled" => AgentRunStatus.Canceled,
            "interrupted" => AgentRunStatus.Interrupted,
            _ => AgentRunStatus.Unknown,
        };
    }

    private Task<CodexAppServerClient> StartAsync(
        string workingDirectory, in CancellationToken cancellationToken, string? credentialVariable = null,
        string? profileDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENAI_BASE_URL")))
        {
            throw new InvalidOperationException("An external OpenAI endpoint override is configured.");
        }

        var launch = CodexLaunch.FromFileName(CodexInstallation.Resolve(options.Executable))
            .WithArgs([.. options.PrefixArguments, "-c", "model_provider=\"openai\"", "app-server",])
            .WithWorkingDirectory(workingDirectory)
            .WithEnvironment("OPENAI_API_KEY", "")
            .WithEnvironment("CODEX_API_KEY", "")
            .WithEnvironment("GITHUB_TOKEN", "")
            .WithEnvironment("GH_TOKEN", "")
            .WithEnvironment("GITLAB_TOKEN", "")
            .WithEnvironment("DEVAGENTS_GITHUB_TOKEN", "")
            .WithEnvironment("DEVAGENTS_GITLAB_TOKEN", "");
        if (!string.IsNullOrWhiteSpace(credentialVariable))
        {
            launch = launch.WithEnvironment(credentialVariable, "");
        }

        if (!string.IsNullOrWhiteSpace(profileDirectory))
        {
            Directory.CreateDirectory(profileDirectory);
            launch = launch.WithEnvironment("CODEX_HOME", profileDirectory);
        }

        return CodexAppServerClient.StartAsync(new CodexAppServerClientOptions()
        {
            Launch = launch,
            DefaultClientInfo = new("devagents", "DevAgents", "0.1.0"),
        }, cancellationToken);
    }

    private string? FindPassenger()
    {
        return options.PassengerExecutableOverride ?? tools.FindPassenger();
    }

    private RuntimeSnapshot Unavailable(RuntimeConnection state, string diagnostic)
    {
        return new(Kind, state, FindPassenger() is not null, null, null,
            ObservationState.Unknown, null, [], UnknownUsage(), diagnostic);
    }

    private static RuntimeUsage UnknownUsage()
    {
        return new(ObservationState.Unknown, null, [], null, false);
    }

    private static bool IsMissingExecutable(Exception exception)
    {
        return exception.GetBaseException() is FileNotFoundException or Win32Exception { NativeErrorCode: 2 or 3, };
    }

    private static bool IsConnectionFailure(Exception exception)
    {
        return exception is InvalidOperationException or IOException or Win32Exception or JsonException
            or UnauthorizedAccessException or TimeoutException
            or CodexAppServerDisconnectedException or CodexAppServerInitializeException or CodexAppServerRequestFailedException;
    }
}