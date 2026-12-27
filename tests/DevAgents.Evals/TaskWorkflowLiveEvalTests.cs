// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowLiveEvalTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Agents.Evaluators;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.EngineeringTools;
using DevAgents.Application.Runtimes;
using DevAgents.Infrastructure.Agents;

using Microsoft.Extensions.Logging.Abstractions;

namespace DevAgents.Evals;

internal sealed class TaskWorkflowLiveEvalTests
{
    [Test]
    public async Task LiveRuntimeRefreshAndLegacyModelNormalizationSmokeAsync()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("DEVAGENTS_RUN_LIVE_EVALS"), "1", StringComparison.Ordinal))
        {
            return;
        }

        var localAppData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevAgents");
        var tools = new StubEngineeringToolLocator();
        IAgentRuntime[] runtimes =
        [
            new CodexAgentRuntime(
                new CodexRuntimeOptions(Environment.GetEnvironmentVariable("DEVAGENTS_CODEX_EXECUTABLE")),
                TimeProvider.System,
                tools),
            new GeminiAgentRuntime(
                new GeminiRuntimeOptions(Environment.GetEnvironmentVariable("DEVAGENTS_GEMINI_EXECUTABLE")),
                TimeProvider.System,
                tools),
        ];
        using var runtimeService = new RuntimeService(
            runtimes,
            new RuntimePreferenceStore(new RuntimePreferenceStoreOptions(Path.Combine(localAppData, "runtime.json"))),
            TimeProvider.System,
            NullLogger<RuntimeService>.Instance);

        var state = await runtimeService.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        var gemini = state.AllRuntimes.FirstOrDefault(r => r.Runtime == RuntimeKind.Gemini);
        var checks = new List<AgentEvalCheck>()
        {
            new(
                "AnyRuntimeObserved",
                state.AllRuntimes.Count > 0,
                state.AllRuntimes.Count > 0 ? 1.0 : 0.0,
                $"Observed {state.AllRuntimes.Count} runtime(s)."),
        };

        if (gemini is { Connection: RuntimeConnection.Connected, Models.Count: > 0, })
        {
            var diag = RuntimeDispatchPolicy.Evaluate(
                gemini, new RuntimePreference(RuntimeKind.Gemini, "gemini-4-neon-low"), isInteractive: true);
            checks.Add(new(
                "GeminiLegacyModelDispatch",
                diag is null,
                diag is null ? 1.0 : 0.0,
                diag ?? "gemini-4-neon-low normalized cleanly against live Gemini catalog."));
        }

        var report = new AgentEvalReport(
            "task-workflow-live-smoke",
            checks.All(item => item.Passed),
            checks.Average(item => item.Score),
            checks);
        await Assert.That(report.Passed).IsTrue();
    }

    private sealed class StubEngineeringToolLocator : IEngineeringToolLocator
    {
        public string FindPassenger()
        {
            return "Passenger";
        }
    }
}