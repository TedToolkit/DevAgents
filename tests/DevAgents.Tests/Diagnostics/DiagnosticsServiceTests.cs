// -----------------------------------------------------------------------
// <copyright file="DiagnosticsServiceTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Agents;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Diagnostics;
using DevAgents.Application.Runtimes;
using DevAgents.Infrastructure.Diagnostics;

using Microsoft.Extensions.Logging;

namespace DevAgents.Tests;

internal sealed partial class DiagnosticsServiceTests
{
    [Test]
    public async Task CaptureSnapshotIncludesRecentLogsAiRunsAndLinkedDevAgentsFilesAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-diag-svc-{Guid.NewGuid():N}");
        var repoDir = Path.Combine(root, "repo");
        var logsDir = Path.Combine(root, "logs");
        var diagDir = Path.Combine(root, "diagnostics");
        try
        {
            var projectId = Guid.NewGuid();
            var taskDir = Path.Combine(repoDir, ".devagents", "tasks", "items");
            var convDir = Path.Combine(repoDir, ".devagents", "conversations");
            Directory.CreateDirectory(taskDir);
            Directory.CreateDirectory(convDir);
            Directory.CreateDirectory(logsDir);

            await File.WriteAllTextAsync(
                Path.Combine(taskDir, "task-5.json"),
                "{\"id\":5,\"token\":\"ghp_SecretTaskToken123456\"}").ConfigureAwait(false);
            await File.WriteAllTextAsync(
                Path.Combine(convDir, "state.json"),
                "{\"messages\":[]}").ConfigureAwait(false);

            var clock = new RuntimeTestClock(RuntimeFixture.ObservedAt);
            var options = new DiagnosticsStoreOptions(logsDir, diagDir, "2026.12.27-test");
            var runStore = new AiRunDiagnosticStore(options, clock);
            var logReader = new DiagnosticLogReader(options, clock);
            var snapshotStore = new DiagnosticSnapshotStore(options, clock);

            using (var fileLogger = new FileLoggerProvider(logsDir, clock))
            {
                var logger = fileLogger.CreateLogger("DevAgents.Application.Tasks.Test");
                using (logger.BeginScope("Task:&5"))
                {
                    LogPlanningStarted(logger);
                }
            }

            var runtimeFixture = new RuntimeFixture();
            using var runtimeService = runtimeFixture.CreateService(clock);
            await runtimeService.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
            var workflow = new AgentWorkflow(
                [runtimeFixture,],
                runtimeService,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<AgentWorkflow>.Instance,
                runStore,
                clock);

            await workflow.ExecuteAsync(
                new AgentExecutionRequest(
                    repoDir,
                    "Analyze task &5 with Bearer secret-bearer-12345",
                    AgentExecutionPriority.Background,
                    DiagnosticContext: new AgentDiagnosticContext(
                        Source: "TaskWorkflow",
                        ProjectName: "TedToolkit/DevAgents",
                        ProjectStateId: projectId,
                        ObjectKind: "Task",
                        ObjectId: 5,
                        Stage: "Planning",
                        Role: "Planner")),
                CancellationToken.None).ConfigureAwait(false);

            var service = new DiagnosticsService(snapshotStore, logReader, runStore, clock);
            var uiContext = new DiagnosticUiContext(
                WorkspaceRoot: root,
                WorkspaceTitle: "TedToolkit",
                ProjectName: "TedToolkit/DevAgents",
                ProjectRepositoryPath: repoDir,
                ProjectStateId: projectId,
                ActiveSurface: "TaskDetail",
                ActiveSubTab: "Workflow",
                ObjectKind: "Task",
                ObjectId: 5,
                ObjectReference: "&5",
                ObjectTitle: "Improve diagnostics",
                BreadcrumbPath: "TedToolkit / DevAgents / Tasks / &5",
                IsChatOpen: true,
                ChatScopeTitle: "Task 5 Chat");

            var result = await service.CaptureSnapshotAsync(
                new DiagnosticSnapshotRequest(uiContext, DiagnosticFeedbackCategory.AiQuality, "Planner missed scope"),
                CancellationToken.None).ConfigureAwait(false);

            await Assert.That(Directory.Exists(result.BundleDirectory)).IsTrue();
            await Assert.That(File.Exists(result.SummaryMarkdownPath)).IsTrue();
            await Assert.That(File.Exists(result.SnapshotJsonPath)).IsTrue();
            await Assert.That(result.IncludedLogLines).IsGreaterThanOrEqualTo(1);
            await Assert.That(result.IncludedAiRunCount).IsEqualTo(1);
            await Assert.That(result.LinkedStateFiles.Count).IsEqualTo(2);

            var recentLog = await File.ReadAllTextAsync(Path.Combine(result.BundleDirectory, "recent.log"))
                .ConfigureAwait(false);
            await Assert.That(recentLog).Contains("Task &5 Planning started.");

            var summary = await File.ReadAllTextAsync(result.SummaryMarkdownPath).ConfigureAwait(false);
            await Assert.That(summary).Contains("TaskDetail / Workflow");
            await Assert.That(summary).Contains("&5: Improve diagnostics");
            await Assert.That(summary).Contains("Planner missed scope");

            var copiedTask = await File.ReadAllTextAsync(Path.Combine(result.BundleDirectory, "context", "task-5.json"))
                .ConfigureAwait(false);
            await Assert.That(copiedTask).DoesNotContain("ghp_SecretTaskToken123456");
            await Assert.That(copiedTask).Contains("[REDACTED]");

            var copiedRuns = Directory.GetFiles(Path.Combine(result.BundleDirectory, "runs"), "*.json");
            await Assert.That(copiedRuns.Length).IsEqualTo(1);
            var runContent = await File.ReadAllTextAsync(copiedRuns[0]).ConfigureAwait(false);
            await Assert.That(runContent).DoesNotContain("secret-bearer-12345");
            await Assert.That(runContent).Contains("[REDACTED]");

            await Assert.That(result.PromptSnippet).Contains(result.SnapshotId);
            await Assert.That(result.PromptSnippet).Contains(result.SummaryMarkdownPath);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Test]
    public async Task AgentWorkflowRecordsFaultedRunDiagnosticAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-diag-fault-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(root);
            var clock = new RuntimeTestClock(RuntimeFixture.ObservedAt);
            var options = new DiagnosticsStoreOptions(
                Path.Combine(root, "logs"),
                Path.Combine(root, "diagnostics"),
                "2026.12.27-test");
            var runStore = new AiRunDiagnosticStore(options, clock);

            var runtimeFixture = new RuntimeFixture();
            runtimeFixture.RunHook = static (_, _) => throw new InvalidOperationException("Simulated runtime crash");
            using var runtimeService = runtimeFixture.CreateService(clock);
            await runtimeService.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
            var workflow = new AgentWorkflow(
                [runtimeFixture,],
                runtimeService,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<AgentWorkflow>.Instance,
                runStore,
                clock);

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await workflow.ExecuteAsync(
                    new AgentExecutionRequest(
                        root,
                        "Faulting prompt",
                        AgentExecutionPriority.UserAction,
                        DiagnosticContext: new AgentDiagnosticContext("Test", Stage: "Validation")),
                    CancellationToken.None).ConfigureAwait(false));

            var recorded = runStore.ReadRecent(null, null, 5);
            await Assert.That(recorded.Count).IsEqualTo(1);
            await Assert.That(recorded[0].Record.Status).IsEqualTo("Faulted");
            await Assert.That(recorded[0].Record.ExceptionType).IsEqualTo(nameof(InvalidOperationException));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Task &5 Planning started.")]
    private static partial void LogPlanningStarted(ILogger logger);
}