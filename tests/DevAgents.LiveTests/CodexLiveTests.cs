// -----------------------------------------------------------------------
// <copyright file="CodexLiveTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Agents;
using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Runtimes;
using DevAgents.Infrastructure.Agents;

using Microsoft.Extensions.Logging.Abstractions;

namespace DevAgents.LiveTests;

internal sealed class CodexLiveTests
{
    [Test]
    public Task ReadOnlyTurnReadsAnUnpromptedValueAsync()
    {
        return VerifyTurnAsync(write: false);
    }

    [Test]
    public Task RedTurnWritesOnlyTheRequestedTestArtifactAsync()
    {
        return VerifyTurnAsync(write: true);
    }

    private static async Task VerifyTurnAsync(bool write)
    {
        Skip.Unless(Environment.GetEnvironmentVariable("DEVAGENTS_RUN_LIVE_CODEX") == "1",
            "Run build/verify-live.ps1 to use the signed-in Codex account.");

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var token = timeout.Token;
        var root = Directory.CreateTempSubdirectory("devagents-live-");
        try
        {
            var folder = root.CreateSubdirectory("worktree");
            var input = Path.Combine(folder.FullName, "challenge.txt");
            var challenge = Guid.NewGuid().ToString("N");
            await File.WriteAllTextAsync(input, challenge, token).ConfigureAwait(false);
            var store = new RuntimePreferenceStore(new RuntimePreferenceStoreOptions(Path.Combine(root.FullName, "runtime.json")));
            store.Write(new RuntimePreference(RuntimeKind.Codex, AllowCreditsOverage: false));
            var codex = new CodexAgentRuntime(
                new CodexRuntimeOptions(Environment.GetEnvironmentVariable("DEVAGENTS_CODEX_EXECUTABLE")), TimeProvider.System);
            using var runtime = new RuntimeService([codex,], store, TimeProvider.System, NullLogger<RuntimeService>.Instance);
            var state = await runtime.RefreshAsync(token).ConfigureAwait(false);
            await Assert.That(state.Snapshot.Connection).IsEqualTo(RuntimeConnection.Connected);
            await Assert.That(state.Snapshot.Models.Count).IsGreaterThan(0);

            var workflow = new AgentWorkflow([codex,], runtime, NullLogger<AgentWorkflow>.Instance);
            AgentRunResult result;
            if (write)
            {
                folder.CreateSubdirectory("tests");
                var permit = new DispatchPermit(Guid.NewGuid(), Guid.NewGuid(),
                    new(RepositoryPlatform.GitHub, new("https://api.github.com/"), 1), 1, 1, "development", folder.FullName,
                    AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode | AgentEffect.WriteWorktreeTests,
                    readOnlyFrame: false, DateTimeOffset.UtcNow);
                result = await workflow.ExecuteStageAsync(permit,
                    "Use the shell to read challenge.txt. Copy its exact single line to tests/proof.txt. "
                    + "Change nothing else. Reply only with DONE or report the exact tool failure.",
                    null, null, null, null, token).ConfigureAwait(false);
            }
            else
            {
                result = await workflow.AnalyzeAsync(folder.FullName,
                    "Use the shell to read challenge.txt. Return only its exact single line, without formatting. "
                    + "If reading fails, report the exact tool failure. Do not change files.", null, token).ConfigureAwait(false);
            }

            Console.WriteLine($"Codex model={result.ModelId} status={result.Status} tokens={result.TokenUsage?.EffectiveTotal}");
            await Assert.That(result.Runtime).IsEqualTo(RuntimeKind.Codex);
            await Assert.That(result.Status).IsEqualTo(AgentRunStatus.Completed);
            await Assert.That(result.IsPartial).IsFalse();
            await Assert.That(string.IsNullOrWhiteSpace(result.ModelId)).IsFalse();
            await Assert.That(string.IsNullOrWhiteSpace(result.SessionId)).IsFalse();
            await Assert.That(result.TokenUsage?.EffectiveTotal ?? 0).IsGreaterThan(0);
            await Assert.That(await File.ReadAllTextAsync(input, token).ConfigureAwait(false)).IsEqualTo(challenge);
            if (write)
            {
                var proof = Path.Combine(folder.FullName, "tests", "proof.txt");
                await Assert.That(File.Exists(proof)).IsTrue();
                await Assert.That(new FileInfo(proof).LinkTarget).IsNull();
                var actual = await File.ReadAllTextAsync(proof, token).ConfigureAwait(false);
                await Assert.That(actual.TrimEnd('\r', '\n')).IsEqualTo(challenge);
            }
            else
            {
                await Assert.That(result.FinalResponse?.Trim()).IsEqualTo(challenge);
            }

            await Assert.That(folder.GetFiles("*", SearchOption.AllDirectories).Length).IsEqualTo(write ? 2 : 1);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}