// -----------------------------------------------------------------------
// <copyright file="CodexLiveSmokeTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Agents;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.EngineeringTools;
using DevAgents.Application.Runtimes;
using DevAgents.Infrastructure.Agents;

using Microsoft.Extensions.Logging.Abstractions;

namespace DevAgents.Evals;

internal sealed class CodexLiveSmokeTests
{
    [Test]
    public async Task LiveAuthenticatedReadOnlyCodexAndPassengerTurnAsync()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("DEVAGENTS_RUN_LIVE_CODEX"), "1", StringComparison.Ordinal))
        {
            return;
        }

        var allowCredits = string.Equals(
            Environment.GetEnvironmentVariable("DEVAGENTS_LIVE_ALLOW_CREDITS"),
            "1",
            StringComparison.Ordinal);

        var tempRoot = Path.Combine(Path.GetTempPath(), $"devagents-live-codex-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var store = new RuntimePreferenceStore(new RuntimePreferenceStoreOptions(Path.Combine(tempRoot, "runtime.json")));
            store.Write(new RuntimePreference(RuntimeKind.Codex, AllowCreditsOverage: allowCredits));

            var codex = new CodexAgentRuntime(new CodexRuntimeOptions(null), TimeProvider.System, new LocalPassengerLocator());
            using var runtimeService = new RuntimeService(
                [codex,],
                store,
                TimeProvider.System,
                NullLogger<RuntimeService>.Instance);

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            var state = await runtimeService.RefreshAsync(timeout.Token).ConfigureAwait(false);
            await Assert.That(state.Snapshot.Connection).IsEqualTo(RuntimeConnection.Connected);
            await Assert.That(state.Snapshot.PassengerAvailable).IsTrue();
            await Assert.That(state.Snapshot.Models.Count).IsGreaterThan(0);

            var repoRoot = FindRepositoryRoot();
            var workflow = new AgentWorkflow([codex,], runtimeService, NullLogger<AgentWorkflow>.Instance);
            var result = await workflow.AnalyzeAsync(
                repoRoot,
                "Use the Passenger workspace tool once and reply in one concise sentence with the loaded solution file name.",
                null,
                timeout.Token).ConfigureAwait(false);

            await Assert.That(result.Runtime).IsEqualTo(RuntimeKind.Codex);
            if (result.Status != AgentRunStatus.Completed)
            {
                throw new InvalidOperationException(
                    $"Expected Completed but got {result.Status}. Diagnostic: {result.Diagnostic}. "
                    + $"Model={result.ModelId}, ToolCalls={result.ToolCalls.Count}, Response={result.FinalResponse}");
            }

            await Assert.That(result.Status).IsEqualTo(AgentRunStatus.Completed);
            await Assert.That(result.IsPartial).IsFalse();
            await Assert.That(string.IsNullOrWhiteSpace(result.FinalResponse)).IsFalse();
            await Assert.That(result.ToolCalls.Any(call => call.Server == "passenger" && call.Status == AgentRunStatus.Completed))
                .IsTrue();
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, true);
            }
        }
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(current.FullName, "DevAgents.slnx")))
        {
            current = current.Parent ?? throw new DirectoryNotFoundException("Repository root not found.");
        }

        return current.FullName;
    }

    private sealed class LocalPassengerLocator : IEngineeringToolLocator
    {
        public string? FindPassenger()
        {
            var configured = Environment.GetEnvironmentVariable("DEVAGENTS_PASSENGER_EXECUTABLE");
            if (!string.IsNullOrWhiteSpace(configured))
            {
                return File.Exists(configured) ? Path.GetFullPath(configured) : null;
            }

            if (OperatingSystem.IsWindows())
            {
                var directory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PassengerIDE");
                return new[]
                {
                    Path.Combine(directory, "current", "Passenger.exe"),
                    Path.Combine(directory, "Passenger.exe"),
                }.FirstOrDefault(File.Exists);
            }

            if (OperatingSystem.IsMacOS())
            {
                const string path = "/Applications/Passenger.app/Contents/MacOS/Passenger";
                return File.Exists(path) ? path : null;
            }

            var localPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".local",
                "bin",
                "passenger-ide");
            return new[] { localPath, "/usr/local/bin/passenger-ide", "/usr/bin/passenger-ide", }
                .FirstOrDefault(File.Exists);
        }
    }
}