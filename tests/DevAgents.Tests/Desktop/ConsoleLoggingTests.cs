// -----------------------------------------------------------------------
// <copyright file="ConsoleLoggingTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Diagnostics;

using DevAgents.Application.Agents;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;
using DevAgents.Application.Runtimes;
using DevAgents.Application.Workspaces;

using Microsoft.Extensions.Logging;

namespace DevAgents.Tests;

internal sealed class ConsoleLoggingTests
{
    /// <summary>Verifies the packaged application version remains machine-readable alongside console logging.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task VersionKeepsConsoleDiagnosticsSeparateAsync()
    {
        var (exitCode, output, diagnostics) = await RunCliAsync(["--version",]).ConfigureAwait(false);
        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output.Trim()).IsEqualTo(typeof(DevAgentsComposition).Assembly.GetName().Version!.ToString());
        await Assert.That(diagnostics).Contains("Starting DevAgents in CLI mode.");
        await Assert.That(diagnostics).Contains("DevAgents exited with code 0.");
    }

    /// <summary>Verifies that CLI diagnostics reach standard error while preserving failed exit and output.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task FailedAnalysisWritesSafeConsoleDiagnosticsAsync()
    {
        const string prompt = "private-prompt-marker";
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var (exitCode, output, diagnostics) = await RunCliAsync(["--analyze", missing, prompt,]).ConfigureAwait(false);

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).IsEqualTo("");
        await Assert.That(diagnostics).Contains("The selected workspace does not exist.");
        await Assert.That(diagnostics).Contains("Z info: DevAgents.Program");
        await Assert.That(diagnostics).Contains("Z warn: DevAgents.Application.Agents.AgentWorkflow");
        await Assert.That(diagnostics).DoesNotContain(prompt);
    }

    /// <summary>Verifies that an existing CLI result and exit code are preserved when diagnostics are redirected.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task RuntimeCheckKeepsConsoleDiagnosticsSeparateAsync()
    {
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var (exitCode, output, diagnostics) = await RunCliAsync(["--check-codex",], missing).ConfigureAwait(false);

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).Contains("Codex: MissingRuntime");
        await Assert.That(output).Contains("Selectable models: 0");
        await Assert.That(output).DoesNotContain("DevAgents.Program");
        await Assert.That(diagnostics).Contains("Z warn: DevAgents.Application.Runtimes.RuntimeService");
        await Assert.That(diagnostics).Contains("MissingRuntime");
        await Assert.That(diagnostics).DoesNotContain("Selectable models:");
    }

    private static async Task<(int ExitCode, string Output, string Diagnostics)> RunCliAsync(string[] arguments, string? executable = null)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "DevAgents.dll"));
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        if (executable is not null)
        {
            start.Environment.Remove("OPENAI_BASE_URL");
            start.Environment["DEVAGENTS_CODEX_EXECUTABLE"] = executable;
            start.Environment["DEVAGENTS_GEMINI_EXECUTABLE"] = executable;
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
        }

        return (process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
    }

    /// <summary>Verifies that agent results are logged by severity without including source prompts or responses.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    [Arguments(AgentRunStatus.Completed, LogLevel.Information)]
    [Arguments(AgentRunStatus.Failed, LogLevel.Warning)]
    public async Task AnalysisLogsOutcomeWithoutPayloadsAsync(AgentRunStatus status, LogLevel level)
    {
        var fixture = new RuntimeFixture();
        fixture.Result = fixture.Result with { Status = status, FinalResponse = "private-response", Diagnostic = "private-diagnostic", };
        var logger = new CapturedLogger<AgentWorkflow>();
        using var runtime = fixture.CreateService();
        var workflow = fixture.CreateWorkflow(runtime, logger);
        var result = await workflow.AnalyzeAsync(Environment.CurrentDirectory, "private-prompt", null, CancellationToken.None)
            .ConfigureAwait(false);

        await Assert.That(result).IsEqualTo(fixture.Result);
        await Assert.That(logger.Entries.Any(entry => entry.Level == LogLevel.Information
            && entry.Message.Contains("Starting read-only analysis", StringComparison.Ordinal))).IsTrue();
        await Assert.That(logger.Entries.Any(entry => entry.Level == level
            && entry.Message.Contains($"status {status}", StringComparison.Ordinal))).IsTrue();
        await Assert.That(string.Join('\n', logger.Entries.Select(entry => entry.Message))).DoesNotContain("private-");
    }

    /// <summary>Verifies that repeated runtime failures are diagnosed without disclosing subscription details.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task RuntimeLogsConnectionChangesAsync()
    {
        var fixture = new RuntimeFixture();
        var logger = new CapturedLogger<RuntimeService>();
        using var runtime = fixture.CreateService(logger: logger);
        await runtime.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        fixture.Snapshot = fixture.Snapshot with { Connection = RuntimeConnection.Failed, Diagnostic = "private-runtime-detail", };
        var failed = await runtime.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        await runtime.RefreshAsync(CancellationToken.None).ConfigureAwait(false);

        await Assert.That(failed.Snapshot.Connection).IsEqualTo(RuntimeConnection.Failed);
        await Assert.That(logger.Entries.Any(entry => entry.Level == LogLevel.Information
            && entry.Message.Contains("Connected", StringComparison.Ordinal))).IsTrue();
        await Assert.That(logger.Entries.Count(entry => entry.Level == LogLevel.Warning
            && entry.Message.Contains("Failed", StringComparison.Ordinal))).IsEqualTo(2);
        await Assert.That(string.Join('\n', logger.Entries.Select(entry => entry.Message))).DoesNotContain("private-runtime-detail");
    }

    /// <summary>Verifies workspace synchronization logs outcomes without exposing provider messages.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task WorkspaceLogsSynchronizationOutcomeAsync()
    {
        var logger = new CapturedLogger<WorkspaceService>();
        using var fixture = new WorkspaceFixture(logger);
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        fixture.GuidanceFailure = new("private-provider-message");
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.Service.State.Projects[0].Issues.State).IsEqualTo(IssueSyncState.Fresh);
        fixture.Failure = new("private-provider-message", false, true);
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);

        await Assert.That(fixture.Service.State.Projects[0].Issues.State).IsEqualTo(IssueSyncState.Stale);
        await Assert.That(logger.Entries.Any(entry => entry.Level == LogLevel.Information
            && entry.Message.Contains("Opened workspace", StringComparison.Ordinal))).IsTrue();
        await Assert.That(logger.Entries.Any(entry => entry.Level == LogLevel.Information
            && entry.Message.Contains("Synchronized issues for repository 42", StringComparison.Ordinal))).IsTrue();
        await Assert.That(logger.Entries.Any(entry => entry.Level == LogLevel.Warning
            && entry.Message.Contains("Target guidance verification failed for repository 42", StringComparison.Ordinal))).IsTrue();
        await Assert.That(logger.Entries.Any(entry => entry.Level == LogLevel.Warning
            && entry.Message.Contains("Issue synchronization rejected for repository 42", StringComparison.Ordinal))).IsTrue();
        await Assert.That(string.Join('\n', logger.Entries.Select(entry => entry.Message))).DoesNotContain("private-provider-message");
    }

    /// <summary>Verifies that repository connection and registration failures do not log credentials.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task WorkspaceConnectionFailuresExcludeCredentialsAsync()
    {
        var logger = new CapturedLogger<WorkspaceService>();
        using var fixture = new WorkspaceFixture(logger);
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        fixture.AccountVerificationFailure = new("private-token", true, false);
        await Assert.That(() => fixture.Service.ConnectAsync("private-token", true, null, CancellationToken.None))
            .Throws<ProviderReadException>();
        fixture.AccountVerificationFailure = null;
        await fixture.Service.ConnectAsync("private-token", true, null, CancellationToken.None).ConfigureAwait(false);
        fixture.RepositoryLookupFailure = new("private-token", false, false);
        await Assert.That(() => fixture.Service.RegisterAsync(fixture.Checkout, "origin",
            fixture.Service.State.Connections[0].Connection.Id, false, CancellationToken.None))
            .Throws<ProviderReadException>();

        await Assert.That(logger.Entries.Any(entry => entry.Level == LogLevel.Warning
            && entry.Message.Contains("Workspace repository connection failed", StringComparison.Ordinal))).IsTrue();
        await Assert.That(logger.Entries.Any(entry => entry.Level == LogLevel.Warning
            && entry.Message.Contains("Workspace repository registration failed", StringComparison.Ordinal))).IsTrue();
        await Assert.That(string.Join('\n', logger.Entries.Select(entry => entry.Message))).DoesNotContain("private-token");
    }

    private sealed class CapturedLogger<T> : ILogger<T>
    {
        public ConcurrentBag<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, formatter(state, exception)));
        }
    }
}