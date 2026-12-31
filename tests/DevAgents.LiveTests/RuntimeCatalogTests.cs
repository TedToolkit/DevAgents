// -----------------------------------------------------------------------
// <copyright file="RuntimeCatalogTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Runtimes;
using DevAgents.Infrastructure.Agents;

using Microsoft.Extensions.Logging.Abstractions;

namespace DevAgents.LiveTests;

internal sealed class RuntimeCatalogTests
{
    [Test]
    public async Task LiveRuntimeRefreshAndLegacyModelNormalizationSmokeAsync()
    {
        Skip.Unless(Environment.GetEnvironmentVariable("DEVAGENTS_RUN_LIVE_EVALS") == "1",
            "Set DEVAGENTS_RUN_LIVE_EVALS=1 to inspect runtime catalogs.");

        var localAppData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevAgents");
        IAgentRuntime[] runtimes =
        [
            new CodexAgentRuntime(
                new CodexRuntimeOptions(Environment.GetEnvironmentVariable("DEVAGENTS_CODEX_EXECUTABLE")),
                TimeProvider.System),
            new GeminiAgentRuntime(
                new GeminiRuntimeOptions(Environment.GetEnvironmentVariable("DEVAGENTS_GEMINI_EXECUTABLE")),
                TimeProvider.System),
        ];
        using var runtimeService = new RuntimeService(
            runtimes,
            new RuntimePreferenceStore(new RuntimePreferenceStoreOptions(Path.Combine(localAppData, "runtime.json"))),
            TimeProvider.System,
            NullLogger<RuntimeService>.Instance);

        var state = await runtimeService.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        var gemini = state.AllRuntimes.FirstOrDefault(r => r.Runtime == RuntimeKind.Gemini);
        await Assert.That(state.AllRuntimes.Count).IsGreaterThan(0);
        Skip.Unless(gemini is { Connection: RuntimeConnection.Connected, Models.Count: > 0, },
            "Gemini normalization requires an authenticated runtime with a model catalog.");
        var diagnostic = RuntimeDispatchPolicy.Evaluate(
            gemini!, new RuntimePreference(RuntimeKind.Gemini, "gemini-4-neon-low"), isInteractive: true);
        await Assert.That(diagnostic).IsNull();
    }
}