// -----------------------------------------------------------------------
// <copyright file="GeminiAgentRuntime.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.EngineeringTools;
using DevAgents.Application.Runtimes;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Agents;

[Singleton<IAgentRuntime>(Mode = ServiceRegistrationMode.TryAddEnumerable)]
public sealed partial class GeminiAgentRuntime(
    GeminiRuntimeOptions options, TimeProvider time, IEngineeringToolLocator tools) : IAgentRuntime
{
    private static readonly IReadOnlyList<RuntimeModel> _defaultModels =
    [
        new("gemini-2.5-pro", "Gemini 2.5 Pro", [], null, true),
        new("gemini-2.5-flash", "Gemini 2.5 Flash", [], null, false),
        new("gemini-2.5-flash-lite", "Gemini 2.5 Flash-Lite", [], null, false),
    ];

    public event EventHandler? CapabilitiesChanged;

    public RuntimeKind Kind
    {
        get
        {
            return RuntimeKind.Gemini;
        }
    }

    public async Task<RuntimeSnapshot> InspectAsync(
        string workingDirectory, string? credentialVariable, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        string executable;
        try
        {
            executable = GeminiInstallation.Resolve(options.Executable);
        }
        catch (Exception exception) when (IsMissingExecutable(exception))
        {
            return Unavailable(RuntimeConnection.MissingRuntime,
                "Gemini CLI was not found. Install @google/gemini-cli or configure DEVAGENTS_GEMINI_EXECUTABLE, then refresh.");
        }

        var configDirectory = GeminiInstallation.ResolveConfigDirectory(options.ConfigDirectoryOverride);
        var auth = GeminiUsageMapping.ReadAuthState(configDirectory);
        if (auth.IsMetered)
        {
            return Unavailable(RuntimeConnection.UnsupportedAuthentication,
                "Google account sign-in is required. Metered API-key and Vertex billing are not used.");
        }

        if (!auth.HasOAuthSession)
        {
            return Unavailable(RuntimeConnection.SignInRequired, "Sign in with Google in Gemini CLI to use Gemini.");
        }

        try
        {
            var probe = await RunProcessAsync(executable, [.. options.PrefixArguments, "--version",], workingDirectory,
                credentialVariable, timeout.Token).ConfigureAwait(false);
            if (probe.ExitCode != 0)
            {
                return Unavailable(RuntimeConnection.Failed, "Gemini CLI failed to respond.");
            }
        }
        catch (Exception exception) when (IsMissingExecutable(exception))
        {
            return Unavailable(RuntimeConnection.MissingRuntime,
                "Gemini CLI was not found. Install @google/gemini-cli or configure DEVAGENTS_GEMINI_EXECUTABLE, then refresh.");
        }
        catch (Exception exception) when (IsExecutionFailure(exception))
        {
            return Unavailable(RuntimeConnection.Failed, "Gemini CLI connection failed. Check the installed runtime and try again.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Unavailable(RuntimeConnection.Failed, "Gemini CLI connection timed out.");
        }

        var accountIdentity = auth.AccountEmail ?? "google-oauth";
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"gemini\n{accountIdentity}")));
        var now = time.GetUtcNow();
        var usage = new RuntimeUsage(ObservationState.Unknown, null, [], true, true, now);
        return new RuntimeSnapshot(Kind, RuntimeConnection.Connected, FindPassenger() is not null, key,
            auth.AccountEmail ?? "Google OAuth", ObservationState.Current, now, _defaultModels, usage, null);
    }

    public async Task<RuntimeSnapshot> SignInAsync(IProgress<Uri> browser, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(browser);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        string executable;
        try
        {
            executable = GeminiInstallation.Resolve(options.Executable);
        }
        catch (Exception exception) when (IsMissingExecutable(exception))
        {
            return Unavailable(RuntimeConnection.MissingRuntime,
                "Gemini CLI was not found. Install @google/gemini-cli or configure DEVAGENTS_GEMINI_EXECUTABLE, then refresh.");
        }

        try
        {
            var startInfo = CreateStartInfo(executable, [.. options.PrefixArguments,], Environment.CurrentDirectory, null);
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
            return await InspectAsync(Environment.CurrentDirectory, null, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Unavailable(RuntimeConnection.Failed, "Gemini sign-in timed out.");
        }
        catch (Exception exception) when (IsExecutionFailure(exception))
        {
            return Unavailable(RuntimeConnection.Failed, "Gemini sign-in failed. Run `gemini` in a terminal to complete Google sign-in.");
        }
    }

    public async Task<AgentRunResult> RunReadOnlyAsync(
        AgentRunRequest request, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        try
        {
            var snapshot = await InspectAsync(request.WorkingDirectory, request.CredentialVariable, timeout.Token)
                .ConfigureAwait(false);
            var policyError = RuntimeDispatchPolicy.Evaluate(snapshot, request.Preference, request.IsInteractive);
            if (snapshot.AccountKey != request.AccountKey || policyError is not null)
            {
                return new AgentRunResult(Kind, request.Preference.ModelId, request.Preference.ReasoningEffort, null, null,
                    AgentRunStatus.Failed, true, null, [], policyError ?? "The runtime account changed before dispatch.");
            }

            var executable = GeminiInstallation.Resolve(options.Executable);
            var args = new List<string>(options.PrefixArguments)
            {
                "--output-format",
                "json",
                "--approval-mode",
                "plan",
                "-p",
                request.Prompt,
            };
            if (!string.IsNullOrWhiteSpace(request.Preference.ModelId))
            {
                args.Add("--model");
                args.Add(request.Preference.ModelId);
            }

            var processResult = await RunProcessAsync(executable, args, request.WorkingDirectory,
                request.CredentialVariable, timeout.Token).ConfigureAwait(false);
            var runResult = GeminiUsageMapping.ParseHeadlessResult(
                processResult.Stdout, processResult.Stderr, processResult.ExitCode, request.Preference);
            if (!string.IsNullOrWhiteSpace(runResult.FinalResponse))
            {
                progress?.Report(new AgentRunEvent(runResult.FinalResponse));
            }

            return runResult;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new AgentRunResult(Kind, request.Preference.ModelId, request.Preference.ReasoningEffort, null, null,
                AgentRunStatus.Interrupted, true, null, [], "The Gemini runtime was interrupted or timed out.");
        }
        catch (Exception exception) when (IsMissingExecutable(exception) || IsExecutionFailure(exception))
        {
            return new AgentRunResult(Kind, request.Preference.ModelId, request.Preference.ReasoningEffort, null, null,
                AgentRunStatus.Failed, true, null, [], "Gemini execution failed. Check the runtime and subscription state.");
        }
        finally
        {
            CapabilitiesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static ProcessStartInfo CreateStartInfo(
        string executable, IReadOnlyList<string> args, string workingDirectory, string? credentialVariable)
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

        startInfo.Environment["GEMINI_API_KEY"] = "";
        startInfo.Environment["GOOGLE_API_KEY"] = "";
        startInfo.Environment["OPENAI_API_KEY"] = "";
        startInfo.Environment["CODEX_API_KEY"] = "";
        startInfo.Environment["GITHUB_TOKEN"] = "";
        startInfo.Environment["GH_TOKEN"] = "";
        startInfo.Environment["GITLAB_TOKEN"] = "";
        startInfo.Environment["DEVAGENTS_GITHUB_TOKEN"] = "";
        startInfo.Environment["DEVAGENTS_GITLAB_TOKEN"] = "";
        if (!string.IsNullOrWhiteSpace(credentialVariable))
        {
            startInfo.Environment[credentialVariable] = "";
        }

        return startInfo;
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunProcessAsync(
        string executable, IReadOnlyList<string> args, string workingDirectory, string? credentialVariable,
        CancellationToken cancellationToken)
    {
        var startInfo = CreateStartInfo(executable, args, workingDirectory, credentialVariable);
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