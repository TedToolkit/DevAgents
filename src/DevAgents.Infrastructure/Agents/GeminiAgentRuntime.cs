// -----------------------------------------------------------------------
// <copyright file="GeminiAgentRuntime.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.EngineeringTools;
using DevAgents.Application.Runtimes;

using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Agents;

[Singleton<IAgentRuntime>(Mode = ServiceRegistrationMode.TryAddEnumerable)]
public sealed partial class GeminiAgentRuntime(
    GeminiRuntimeOptions options,
    TimeProvider time,
    IEngineeringToolLocator tools,
    IOptions<AgentRuntimeOptions>? runtimeOptions = null) : IAgentRuntime
{
    private readonly AgentRuntimeOptions _runtimeOptions = runtimeOptions?.Value ?? new();

    private static readonly string[] _clearedEnvironmentVariables =
    [
        "GEMINI_API_KEY",
        "GOOGLE_API_KEY",
        "OPENAI_API_KEY",
        "CODEX_API_KEY",
        "GITHUB_TOKEN",
        "GH_TOKEN",
        "GITLAB_TOKEN",
        "DEVAGENTS_GITHUB_TOKEN",
        "DEVAGENTS_GITLAB_TOKEN",
    ];

    private static readonly IReadOnlyList<RuntimeModel> _defaultModels =
    [
        new("gemini-2.5-pro", "Gemini 2.5 Pro", [], null, true),
        new("gemini-2.5-flash", "Gemini 2.5 Flash", [], null, false),
        new("gemini-2.5-flash-lite", "Gemini 2.5 Flash-Lite", [], null, false),
    ];

    private static readonly IReadOnlyList<RuntimeModel> _defaultAgyModels =
    [
        new("gemini-4-neon", "Gemini 4 Neon", ["low", "medium", "high", "xhigh",], "high", true),
        new("gemini-4-carbon", "Gemini 4 Carbon", [], null, false),
        new("gemini-4-hydrogen", "Gemini 4 Hydrogen", [], null, false),
    ];

    public event EventHandler? CapabilitiesChanged;

    public RuntimeKind Kind
    {
        get
        {
            return RuntimeKind.Gemini;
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
        timeout.CancelAfter(_runtimeOptions.GeminiProbeTimeout);
        GeminiInstallation.ResolvedGeminiExecutable resolved;
        try
        {
            resolved = GeminiInstallation.ResolveExecutable(options.Executable);
        }
        catch (Exception exception) when (IsMissingExecutable(exception))
        {
            return Unavailable(RuntimeConnection.MissingRuntime,
                "Antigravity CLI (agy) or Gemini CLI was not found. Follow the setup steps in Add AI, then refresh.");
        }

        var configDirectory = GeminiInstallation.ResolveConfigDirectory(
            string.IsNullOrWhiteSpace(profileDirectory) ? options.ConfigDirectoryOverride : profileDirectory);
        if (resolved.IsAntigravityCli)
        {
            return await InspectAntigravityAsync(
                    resolved.Path, configDirectory, workingDirectory, credentialVariable, profileDirectory, timeout.Token)
                .ConfigureAwait(false);
        }

        return await InspectLegacyGeminiAsync(
                resolved.Path, configDirectory, workingDirectory, credentialVariable, profileDirectory, timeout.Token)
            .ConfigureAwait(false);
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
        GeminiInstallation.ResolvedGeminiExecutable resolved;
        try
        {
            resolved = GeminiInstallation.ResolveExecutable(options.Executable);
        }
        catch (Exception exception) when (IsMissingExecutable(exception))
        {
            return Unavailable(RuntimeConnection.MissingRuntime,
                "Antigravity CLI (agy) or Gemini CLI was not found. Follow the setup steps in Add AI, then refresh.");
        }

        try
        {
            IReadOnlyList<string> args = resolved.IsAntigravityCli
                ? [.. options.PrefixArguments, "login",]
                : [.. options.PrefixArguments,];
            var startInfo = CreateStartInfo(resolved.Path, args, Environment.CurrentDirectory, null, profileDirectory);
            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Could not start Gemini CLI for sign-in.");
            var reported = false;
            void ScanLine(string? line)
            {
                if (reported || string.IsNullOrWhiteSpace(line))
                {
                    return;
                }

                var match = GoogleAuthUrlPattern().Match(line);
                if (!match.Success || !Uri.TryCreate(match.Value, UriKind.Absolute, out var uri))
                {
                    return;
                }

                reported = true;
                browser.Report(uri);
            }

            var stdoutTask = ReadLinesAsync(process.StandardOutput, ScanLine, timeout.Token);
            var stderrTask = ReadLinesAsync(process.StandardError, ScanLine, timeout.Token);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
            return await InspectAsync(Environment.CurrentDirectory, null, profileDirectory, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Unavailable(RuntimeConnection.Failed, "Gemini sign-in timed out.");
        }
        catch (Exception exception) when (IsExecutionFailure(exception))
        {
            return Unavailable(RuntimeConnection.Failed,
                resolved.IsAntigravityCli
                    ? "Sign-in failed. Run `agy login` in a terminal or sign in to Antigravity App."
                    : "Gemini sign-in failed. Run `gemini` in a terminal to complete Google sign-in.");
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
            throw new InvalidOperationException("Writable Gemini execution requires worktree write or verification effects.");
        }

        return RunCoreAsync(request, progress, writable: true, cancellationToken);
    }

    public async Task ArchiveSessionAsync(
        string sessionId, string workingDirectory, string? profileDirectory, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return;
        }

        try
        {
            var resolved = GeminiInstallation.ResolveExecutable(options.Executable);
            if (!resolved.IsAntigravityCli)
            {
                return;
            }

            await TryCleanAgyConversationAsync(resolved.Path, sessionId, workingDirectory, null, profileDirectory)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (IsMissingExecutable(exception) || IsExecutionFailure(exception)
            || exception is OperationCanceledException)
        {
            // Best-effort archive cleanup.
        }
    }

    private static readonly TimeSpan[] _reconnectBackoff =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4),
        TimeSpan.FromSeconds(8),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(30),
    ];

    private async Task<AgentRunResult> RunCoreAsync(
        AgentRunRequest request, IProgress<AgentRunEvent>? progress, bool writable, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var activeSessionId = request.ResumeSessionId;
        var attempt = 0;
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string? tempSchemaPath = null;
                try
                {
                    var snapshot = await InspectAsync(
                            request.WorkingDirectory, request.CredentialVariable, request.ProfileDirectory, cancellationToken)
                        .ConfigureAwait(false);
                    var policyError = RuntimeDispatchPolicy.Evaluate(snapshot, request.Preference, request.IsInteractive);
                    if (snapshot.AccountKey != request.AccountKey || policyError is not null)
                    {
                        return new AgentRunResult(Kind, request.Preference.ModelId, request.Preference.ReasoningEffort,
                            activeSessionId, null, AgentRunStatus.Failed, true, null, [],
                            policyError ?? "The runtime account changed before dispatch.");
                    }

                    var currentRequest = string.Equals(activeSessionId, request.ResumeSessionId, StringComparison.Ordinal)
                        ? request
                        : request with { ResumeSessionId = activeSessionId, };
                    var resolved = GeminiInstallation.ResolveExecutable(options.Executable);
                    var args = BuildRunArguments(resolved.IsAntigravityCli, currentRequest, writable, ref tempSchemaPath);
                    if (tempSchemaPath is not null && currentRequest.OutputSchema is { } schema)
                    {
                        await File.WriteAllTextAsync(tempSchemaPath, JsonSerializer.Serialize(schema), cancellationToken)
                            .ConfigureAwait(false);
                    }

                    var processResult = await RunProcessAsync(resolved.Path, args, currentRequest.WorkingDirectory,
                        currentRequest.CredentialVariable, currentRequest.ProfileDirectory, cancellationToken)
                        .ConfigureAwait(false);
                    var runResult = GeminiUsageMapping.ParseHeadlessResult(
                        processResult.Stdout, processResult.Stderr, processResult.ExitCode, currentRequest.Preference);
                    if (!string.IsNullOrWhiteSpace(runResult.SessionId))
                    {
                        activeSessionId = runResult.SessionId;
                    }

                    if (runResult.Status != AgentRunStatus.Completed
                        && IsTransientDisconnectDiagnostic(runResult.Diagnostic, processResult.Stderr))
                    {
                        var retryDelay = _reconnectBackoff[Math.Min(attempt, _reconnectBackoff.Length - 1)];
                        attempt++;
                        progress?.Report(new AgentRunEvent("Connection lost. Reconnecting..."));
                        await Task.Delay(retryDelay, time, cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(runResult.FinalResponse))
                    {
                        progress?.Report(new AgentRunEvent(runResult.FinalResponse));
                    }

                    if (currentRequest.ArchiveSessionAfterCompletion && resolved.IsAntigravityCli
                        && !string.IsNullOrWhiteSpace(runResult.SessionId))
                    {
                        await TryCleanAgyConversationAsync(
                            resolved.Path, runResult.SessionId, currentRequest.WorkingDirectory,
                            currentRequest.CredentialVariable, currentRequest.ProfileDirectory).ConfigureAwait(false);
                    }

                    return runResult;
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested
                    && IsTransientDisconnect(exception))
                {
                    var retryDelay = _reconnectBackoff[Math.Min(attempt, _reconnectBackoff.Length - 1)];
                    attempt++;
                    progress?.Report(new AgentRunEvent("Connection lost. Reconnecting..."));
                    await Task.Delay(retryDelay, time, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (IsMissingExecutable(exception) || IsExecutionFailure(exception))
                {
                    return new AgentRunResult(Kind, request.Preference.ModelId, request.Preference.ReasoningEffort,
                        activeSessionId, null, AgentRunStatus.Failed, true, null, [],
                        "Gemini execution failed. Check the runtime and subscription state.");
                }
                finally
                {
                    if (tempSchemaPath is not null && File.Exists(tempSchemaPath))
                    {
                        try
                        {
                            File.Delete(tempSchemaPath);
                        }
                        catch (IOException)
                        {
                            // Best-effort temp schema cleanup.
                        }
                    }
                }
            }
        }
        finally
        {
            CapabilitiesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal static bool IsTransientDisconnect(Exception exception)
    {
        if (IsMissingExecutable(exception))
        {
            return false;
        }

        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is IOException or TimeoutException or HttpRequestException or SocketException)
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsTransientDisconnectDiagnostic(string? diagnostic, string? stderr)
    {
        var combined = $"{diagnostic}\n{stderr}";
        if (string.IsNullOrWhiteSpace(combined)
            || combined.Contains("sign in", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("authentication", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("quota", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("usage limit", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return combined.Contains("disconnect", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("connection", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("network", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("econnreset", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("etimedout", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("fetch failed", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("socket hang up", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("temporarily unavailable", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("502", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("503", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("504", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<RuntimeSnapshot> InspectAntigravityAsync(
        string executable, string configDirectory, string workingDirectory, string? credentialVariable,
        string? profileDirectory, CancellationToken cancellationToken)
    {
        if (GeminiUsageMapping.IsAgyMeteredProviderConfigured(configDirectory))
        {
            return Unavailable(RuntimeConnection.UnsupportedAuthentication,
                "Google account sign-in is required. Metered Gemini API key billing is not used.");
        }

        var (loginStatus, failure) = await TryRunProbeAsync(
            executable, [.. options.PrefixArguments, "login", "--status",],
            workingDirectory, credentialVariable, profileDirectory, "Antigravity CLI", cancellationToken).ConfigureAwait(false);
        if (failure is not null)
        {
            return failure;
        }

        if (loginStatus.ExitCode != 0)
        {
            return Unavailable(RuntimeConnection.SignInRequired,
                "Sign in with Google using Antigravity App or `agy login`, then refresh.");
        }

        var now = time.GetUtcNow();
        var usageTask = ReadAgyUsageAsync(executable, workingDirectory, credentialVariable, profileDirectory, now, cancellationToken);
        var modelsTask = ReadAgyModelsAsync(executable, workingDirectory, credentialVariable, profileDirectory, cancellationToken);
        var creditsTask = ReadAgyCreditsAsync(
            executable, configDirectory, workingDirectory, credentialVariable, profileDirectory, cancellationToken);
        await Task.WhenAll(usageTask, modelsTask, creditsTask).ConfigureAwait(false);

        var usageSnapshot = await usageTask.ConfigureAwait(false);
        var models = await modelsTask.ConfigureAwait(false);
        var credits = await creditsTask.ConfigureAwait(false);
        var usage = usageSnapshot.Usage;
        if (credits is not null)
        {
            usage = usage with { Credits = credits, };
        }
        else if (usage.Credits is { } existingCredits && existingCredits.OverageEnabled is null)
        {
            var g1Enabled = GeminiUsageMapping.IsAgyG1CreditsEnabled(configDirectory);
            usage = usage with { Credits = existingCredits with { OverageEnabled = g1Enabled, }, };
        }

        var statusIdentity = FirstNonEmptyLine(loginStatus.Stdout) ?? FirstNonEmptyLine(loginStatus.Stderr);
        var accountName = ExtractAccountName(statusIdentity);
        var plan = usageSnapshot.Plan ?? "Google AI";
        var accountKeySource = accountName ?? statusIdentity ?? plan;
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"agy\n{accountKeySource}")));
        return new RuntimeSnapshot(Kind, RuntimeConnection.Connected, FindPassenger() is not null, key,
            plan, ObservationState.Current, now, models, usage, null, AccountName: accountName);
    }

    private async Task<GeminiUsageMapping.AgyUsageSnapshot> ReadAgyUsageAsync(
        string executable, string workingDirectory, string? credentialVariable, string? profileDirectory,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        try
        {
            var usageResult = await RunProcessAsync(executable, [.. options.PrefixArguments, "usage", "--json",],
                workingDirectory, credentialVariable, profileDirectory, cancellationToken).ConfigureAwait(false);
            if (usageResult.ExitCode == 0 && !string.IsNullOrWhiteSpace(usageResult.Stdout))
            {
                return GeminiUsageMapping.MapAgyUsage(usageResult.Stdout, now);
            }
        }
        catch (Exception exception) when (IsExecutionFailure(exception) || exception is OperationCanceledException)
        {
            // Usage telemetry failure leaves Usage in Unknown state without blocking connection.
        }

        return new(new RuntimeUsage(ObservationState.Unknown, null, [], true, true, now), null);
    }

    private async Task<RuntimeCredits?> ReadAgyCreditsAsync(
        string executable, string configDirectory, string workingDirectory, string? credentialVariable,
        string? profileDirectory, CancellationToken cancellationToken)
    {
        var g1Enabled = GeminiUsageMapping.IsAgyG1CreditsEnabled(configDirectory);
        try
        {
            var creditsResult = await RunProcessAsync(
                executable,
                [.. options.PrefixArguments, "-p", "/credits", "--output-format", "json", "--no-server",],
                workingDirectory, credentialVariable, profileDirectory, cancellationToken).ConfigureAwait(false);
            if (creditsResult.ExitCode == 0 && !string.IsNullOrWhiteSpace(creditsResult.Stdout))
            {
                return GeminiUsageMapping.MapAgyCredits(creditsResult.Stdout, g1Enabled);
            }
        }
        catch (Exception exception) when (IsExecutionFailure(exception) || exception is OperationCanceledException)
        {
            // Credits telemetry failure leaves Credits null without blocking connection.
        }

        return null;
    }

    private async Task<IReadOnlyList<RuntimeModel>> ReadAgyModelsAsync(
        string executable, string workingDirectory, string? credentialVariable, string? profileDirectory,
        CancellationToken cancellationToken)
    {
        try
        {
            var modelsResult = await RunProcessAsync(executable, [.. options.PrefixArguments, "models",],
                workingDirectory, credentialVariable, profileDirectory, cancellationToken).ConfigureAwait(false);
            if (modelsResult.ExitCode == 0)
            {
                var parsedModels = GeminiUsageMapping.ParseAgyModels(modelsResult.Stdout);
                if (parsedModels.Count > 0)
                {
                    return parsedModels;
                }
            }
        }
        catch (Exception exception) when (IsExecutionFailure(exception) || exception is OperationCanceledException)
        {
            // Fall back to default model list when `agy models` fails.
        }

        return _defaultAgyModels;
    }

    private async Task<RuntimeSnapshot> InspectLegacyGeminiAsync(
        string executable, string configDirectory, string workingDirectory, string? credentialVariable,
        string? profileDirectory, CancellationToken cancellationToken)
    {
        var auth = GeminiUsageMapping.ReadAuthState(configDirectory);
        if (auth.IsMetered)
        {
            return Unavailable(RuntimeConnection.UnsupportedAuthentication,
                "Google account sign-in is required. Metered API-key and Vertex billing is not used.");
        }

        if (!auth.HasOAuthSession)
        {
            return Unavailable(RuntimeConnection.SignInRequired, "Sign in with Google in Gemini CLI to use Gemini.");
        }

        var (probe, failure) = await TryRunProbeAsync(
            executable, [.. options.PrefixArguments, "--version",],
            workingDirectory, credentialVariable, profileDirectory, "Gemini CLI", cancellationToken).ConfigureAwait(false);
        if (failure is not null)
        {
            return failure;
        }

        if (probe.ExitCode != 0)
        {
            return Unavailable(RuntimeConnection.Failed, "Gemini CLI failed to respond.");
        }

        var accountIdentity = auth.AccountEmail ?? "google-oauth";
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"gemini\n{accountIdentity}")));
        var now = time.GetUtcNow();
        var usage = new RuntimeUsage(ObservationState.Unknown, null, [], true, true, now);
        return new RuntimeSnapshot(Kind, RuntimeConnection.Connected, FindPassenger() is not null, key,
            "Google OAuth", ObservationState.Current, now, _defaultModels, usage, null, AccountName: auth.AccountEmail);
    }

    private static string? ExtractAccountName(string? statusLine)
    {
        if (string.IsNullOrWhiteSpace(statusLine))
        {
            return null;
        }

        var text = statusLine.Trim();
        const string signedInPrefix = "Signed in as ";
        if (text.StartsWith(signedInPrefix, StringComparison.OrdinalIgnoreCase))
        {
            text = text[signedInPrefix.Length..].Trim();
        }

        var parenIndex = text.IndexOf(" (", StringComparison.Ordinal);
        if (parenIndex > 0)
        {
            text = text[..parenIndex].Trim();
        }

        text = text.TrimEnd('.');
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static string? FirstNonEmptyLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        foreach (var raw in text.Split(['\r', '\n',], StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = raw.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed))
            {
                return trimmed;
            }
        }

        return null;
    }

    private async Task TryCleanAgyConversationAsync(
        string executable, string sessionId, string workingDirectory, string? credentialVariable,
        string? profileDirectory)
    {
        try
        {
            using var cleanup = new CancellationTokenSource(_runtimeOptions.CleanupTimeout);
            _ = await RunProcessAsync(
                executable, [.. options.PrefixArguments, "conversations", "clean", "--yes", sessionId,],
                workingDirectory, credentialVariable, profileDirectory, cleanup.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsMissingExecutable(exception) || IsExecutionFailure(exception)
            || exception is OperationCanceledException)
        {
            // Best-effort conversation archive/cleanup should never fail a completed stage.
        }
    }

    private static ProcessStartInfo CreateStartInfo(
        string executable, IReadOnlyList<string> args, string workingDirectory, string? credentialVariable,
        string? profileDirectory = null)
    {
        var startInfo = new ProcessStartInfo(executable)
        {
            WorkingDirectory = Directory.Exists(workingDirectory) ? workingDirectory : Environment.CurrentDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        foreach (var variable in _clearedEnvironmentVariables)
        {
            startInfo.Environment[variable] = "";
        }

        if (!string.IsNullOrWhiteSpace(credentialVariable))
        {
            startInfo.Environment[credentialVariable] = "";
        }

        if (!string.IsNullOrWhiteSpace(profileDirectory))
        {
            Directory.CreateDirectory(profileDirectory);
            startInfo.Environment["GEMINI_CLI_HOME"] = profileDirectory;
            startInfo.Environment["XDG_CONFIG_HOME"] = profileDirectory;
            startInfo.Environment["AGY_CONFIG_DIR"] = Path.Combine(profileDirectory, "antigravity-cli");
        }

        return startInfo;
    }

    internal List<string> BuildRunArguments(
        bool isAntigravityCli, AgentRunRequest request, bool writable, ref string? tempSchemaPath)
    {
        var args = new List<string>(options.PrefixArguments);
        if (isAntigravityCli)
        {
            var mode = writable ? "accept-edits" : "plan";
            var allowCommand = writable && (request.AllowedEffects & AgentEffect.RunVerificationScript) != 0;
            var settingsJson = allowCommand
                ? "{\"useG1Credits\":false,\"modelProvider\":\"\",\"permissions\":{\"allow\":[\"command(*)\"]}}"
                : "{\"useG1Credits\":false,\"modelProvider\":\"\",\"permissions\":{\"deny\":[\"command(*)\"]}}";
            args.AddRange(["-p", request.Prompt, "--output-format", "json", "--mode", mode, "--settings", settingsJson,]);
            if (!string.IsNullOrWhiteSpace(request.Preference.ModelId))
            {
                args.AddRange(["--model", request.Preference.ModelId,]);
            }

            if (!string.IsNullOrWhiteSpace(request.Preference.ReasoningEffort))
            {
                args.AddRange(["--effort", request.Preference.ReasoningEffort,]);
            }

            if (!string.IsNullOrWhiteSpace(request.ResumeSessionId))
            {
                args.AddRange(["--resume", request.ResumeSessionId,]);
            }

            if (request.OutputSchema is not null)
            {
                tempSchemaPath = Path.Combine(Path.GetTempPath(), $"devagents-schema-{Guid.NewGuid():N}.json");
                args.AddRange(["--json-schema", tempSchemaPath,]);
            }

            return args;
        }

        var approvalMode = writable ? "auto_edit" : "plan";
        args.AddRange(["--output-format", "json", "--approval-mode", approvalMode, "-p", request.Prompt,]);
        if (!string.IsNullOrWhiteSpace(request.Preference.ModelId))
        {
            args.AddRange(["--model", request.Preference.ModelId,]);
        }

        return args;
    }

    private async Task<((int ExitCode, string Stdout, string Stderr) Result, RuntimeSnapshot? Failure)> TryRunProbeAsync(
        string executable, IReadOnlyList<string> args, string workingDirectory, string? credentialVariable,
        string? profileDirectory, string runtimeLabel, CancellationToken cancellationToken)
    {
        try
        {
            var result = await RunProcessAsync(
                executable, args, workingDirectory, credentialVariable, profileDirectory, cancellationToken).ConfigureAwait(false);
            return (result, null);
        }
        catch (Exception exception) when (IsMissingExecutable(exception))
        {
            return (default, Unavailable(RuntimeConnection.MissingRuntime,
                "Antigravity CLI (agy) or Gemini CLI was not found. Follow the setup steps in Add AI, then refresh."));
        }
        catch (Exception exception) when (IsExecutionFailure(exception))
        {
            return (default, Unavailable(RuntimeConnection.Failed,
                $"{runtimeLabel} connection failed. Check the installed runtime and try again."));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (default, Unavailable(RuntimeConnection.Failed, $"{runtimeLabel} connection timed out."));
        }
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunProcessAsync(
        string executable, IReadOnlyList<string> args, string workingDirectory, string? credentialVariable,
        string? profileDirectory, CancellationToken cancellationToken)
    {
        var startInfo = CreateStartInfo(executable, args, workingDirectory, credentialVariable, profileDirectory);
        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start Gemini CLI.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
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

            throw;
        }

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        return (process.ExitCode, stdout, stderr);
    }

    private static async Task ReadLinesAsync(
        StreamReader reader, Action<string?> onLine, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            onLine(line);
        }
    }

    private string? FindPassenger()
    {
        return options.PassengerExecutableOverride ?? tools.FindPassenger();
    }

    private RuntimeSnapshot Unavailable(RuntimeConnection state, string diagnostic)
    {
        return new(Kind, state, FindPassenger() is not null, null, null,
            ObservationState.Unknown, null, [], new RuntimeUsage(ObservationState.Unknown, null, [], null, false), diagnostic);
    }

    private static bool IsMissingExecutable(Exception exception)
    {
        return exception.GetBaseException() is FileNotFoundException or Win32Exception { NativeErrorCode: 2 or 3, };
    }

    private static bool IsExecutionFailure(Exception exception)
    {
        return exception is InvalidOperationException or IOException or Win32Exception or UnauthorizedAccessException or TimeoutException;
    }

    [GeneratedRegex(@"https://accounts\.google\.com/[^\s""'<>]+", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex GoogleAuthUrlPattern();
}