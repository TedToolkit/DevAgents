// -----------------------------------------------------------------------
// <copyright file="AiRunDiagnosticStoreTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Diagnostics;
using DevAgents.Infrastructure.Diagnostics;

namespace DevAgents.Tests;

internal sealed class AiRunDiagnosticStoreTests
{
    [Test]
    public async Task WriteAndReadRecentPrioritizesMatchingProjectAndObjectAndCleansExpiredDaysAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-diag-runs-{Guid.NewGuid():N}");
        try
        {
            var clock = new RuntimeTestClock(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero));
            var options = new DiagnosticsStoreOptions(
                Path.Combine(root, "logs"),
                Path.Combine(root, "diagnostics"),
                "1.0.0-test");
            var store = new AiRunDiagnosticStore(options, clock);

            var expiredDir = Path.Combine(store.RunsDirectory, "20261210");
            Directory.CreateDirectory(expiredDir);
            await File.WriteAllTextAsync(Path.Combine(expiredDir, "old.json"), "{}").ConfigureAwait(false);

            var projectId = Guid.NewGuid();
            var otherProjectId = Guid.NewGuid();

            store.Write(CreateRecord("run-other", clock.GetUtcNow().AddMinutes(-3), otherProjectId, 9));
            store.Write(CreateRecord("run-match", clock.GetUtcNow().AddMinutes(-2), projectId, 5));
            store.Write(CreateRecord("run-latest", clock.GetUtcNow().AddMinutes(-1), otherProjectId, 11));

            var results = store.ReadRecent(projectId, 5, maxCount: 2);

            await Assert.That(results.Count).IsEqualTo(2);
            await Assert.That(results[0].Record.DiagnosticRunId).IsEqualTo("run-match");
            await Assert.That(Directory.Exists(expiredDir)).IsFalse();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static AiRunDiagnosticRecord CreateRecord(
        string runId,
        in DateTimeOffset startedAt,
        in Guid projectStateId,
        int objectId)
    {
        return new(
            SchemaVersion: 1,
            DiagnosticRunId: runId,
            StartedAt: startedAt,
            FinishedAt: startedAt.AddSeconds(1),
            DurationMs: 1000,
            WorkingDirectory: "C:/repo",
            Priority: "Background",
            IsInteractive: false,
            Context: new AgentDiagnosticContext(
                "TaskWorkflow", "TedToolkit/DevAgents", projectStateId, "Task", objectId, "Planning", "Planner"),
            Runtime: RuntimeKind.Gemini,
            ModelId: "gemini-test",
            ReasoningEffort: "low",
            SessionId: "sess-1",
            ProviderRunId: "prov-1",
            Status: "Completed",
            IsPartial: false,
            TokenUsage: new AgentTokenUsage(100, 20, 0, 0, 120),
            PromptLength: 10,
            Prompt: "test prompt",
            FinalResponse: "ok",
            Diagnostic: null,
            ExceptionType: null,
            ExceptionMessage: null,
            ToolCalls: []);
    }
}