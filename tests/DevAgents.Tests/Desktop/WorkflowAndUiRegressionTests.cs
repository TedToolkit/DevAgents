// -----------------------------------------------------------------------
// <copyright file="WorkflowAndUiRegressionTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Avalonia;
using Avalonia.Threading;

using DevAgents.Agents;
using DevAgents.Agents.Planning;
using DevAgents.Agents.Review;
using DevAgents.Agents.Validation;
using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Issues;
using DevAgents.Application.Runtimes;
using DevAgents.Application.Tasks;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Infrastructure.Agents;
using DevAgents.Infrastructure.Tasks;

using Material.Icons;

namespace DevAgents.Tests;

internal sealed class WorkflowAndUiRegressionTests
{
    [Before(HookType.Class)]
    public static async Task InitializeWorkflowThemeAsync()
    {
        // Workflow view models use shared Avalonia brushes. Create those on the UI dispatcher before parallel tests.
        await DesktopHeadlessAppBuilder.DispatchAsync(() => Task.FromResult(true), CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task StrictJsonSchemaBuilderSetsAdditionalPropertiesFalseAndAllRequiredAsync()
    {
        JsonTypeInfo[] types =
        [
            AgentReviewJsonContext.Default.TaskReviewPayload,
            AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload,
            AgentValidationJsonContext.Default.TaskValidationResponse,
            PlannerJsonContext.Default.TaskDefinition,
            PlannerJsonContext.Default.PlannerProposal,
            PlannerJsonContext.Default.BatchPlannerProposal,
            ChatJsonContext.Default.IssueAuthorProposal,
            IssueDefinitionJsonContext.Default.IssueDefinitionDraft,
        ];

        foreach (var type in types)
        {
            var schema = StrictJsonSchemaBuilder.Build(type);
            await AssertStrictObjectSchemasAsync(schema).ConfigureAwait(false);
        }
    }

    private static async Task AssertStrictObjectSchemasAsync(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                await AssertStrictObjectSchemasAsync(item).ConfigureAwait(false);
            }

            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (element.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object)
        {
            await Assert.That(element.TryGetProperty("additionalProperties", out var addProps)).IsTrue();
            await Assert.That(addProps.ValueKind).IsEqualTo(JsonValueKind.False);
            await Assert.That(element.TryGetProperty("required", out var req)).IsTrue();
            await Assert.That(req.ValueKind).IsEqualTo(JsonValueKind.Array);

            var requiredKeys = req.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString()!)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var prop in props.EnumerateObject())
            {
                await Assert.That(requiredKeys.Contains(prop.Name)).IsTrue();
            }
        }

        foreach (var property in element.EnumerateObject())
        {
            await AssertStrictObjectSchemasAsync(property.Value).ConfigureAwait(false);
        }
    }

    [Test]
    public async Task CodexAndGeminiExtractDiagnosticsAndTokenUsageAsync()
    {
        const string errorJson =
            """{"message":"Invalid schema for response_format 'codex_output_schema'.","additionalDetails":"schema.additionalProperties"}""";
        using var codexErrorDoc = JsonDocument.Parse(errorJson);
        var codexDiagnostic = CodexAgentRuntime.ExtractErrorDiagnostic(codexErrorDoc.RootElement);
        await Assert.That(codexDiagnostic).Contains("codex_output_schema");
        await Assert.That(codexDiagnostic).Contains("additionalProperties");

        const string usageJson = """
            {
              "total": {
                "inputTokens": 8200,
                "cachedInputTokens": 4100,
                "outputTokens": 1900,
                "reasoningOutputTokens": 2300,
                "totalTokens": 12400
              }
            }
            """;
        using var codexUsageDoc = JsonDocument.Parse(usageJson);
        var parsedCodex = CodexAgentRuntime.TryParseTokenUsage(codexUsageDoc.RootElement, out var codexUsage);
        await Assert.That(parsedCodex).IsTrue();
        await Assert.That(codexUsage.InputTokens).IsEqualTo(8200L);
        await Assert.That(codexUsage.CachedInputTokens).IsEqualTo(4100L);
        await Assert.That(codexUsage.OutputTokens).IsEqualTo(1900L);
        await Assert.That(codexUsage.ThinkingTokens).IsEqualTo(2300L);
        await Assert.That(codexUsage.EffectiveTotal).IsEqualTo(12400L);

        const string geminiJson = """
            {
              "conversation_id": "conv-1",
              "model": "gemini-4-neon",
              "response": "Done.",
              "usage": {
                "input_tokens": 1200,
                "output_tokens": 300,
                "thinking_tokens": 100,
                "cache_read_tokens": 400,
                "total_tokens": 1600
              }
            }
            """;
        var geminiResult = GeminiUsageMapping.ParseHeadlessResult(
            geminiJson, "", 0, new RuntimePreference(RuntimeKind.Gemini, "gemini-4-neon"));
        await Assert.That(geminiResult.TokenUsage).IsNotNull();
        await Assert.That(geminiResult.TokenUsage!.EffectiveTotal).IsEqualTo(1600L);
        await Assert.That(geminiResult.TokenUsage.ThinkingTokens).IsEqualTo(100L);
    }

    [Test]
    public async Task VerificationRunnerAvoidsSkDashFalsePositivesAndCatchesRealSecretsAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-doc-verify-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            await RunGitAsync(root, ["init",]).ConfigureAwait(false);
            await RunGitAsync(root, ["config", "user.email", "test@local",]).ConfigureAwait(false);
            await RunGitAsync(root, ["config", "user.name", "Test",]).ConfigureAwait(false);

            var docsDir = Path.Combine(root, "docs", "development");
            Directory.CreateDirectory(docsDir);
            var targetFile = Path.Combine(docsDir, "workflow-quickstart.md");
            await File.WriteAllTextAsync(targetFile, "# Initial\n").ConfigureAwait(false);
            await RunGitAsync(root, ["add", "-A",]).ConfigureAwait(false);
            await RunGitAsync(root, ["commit", "-m", "init",]).ConfigureAwait(false);
            var baseSha = (await RunGitAsync(root, ["rev-parse", "HEAD",]).ConfigureAwait(false)).Trim();

            await File.WriteAllTextAsync(
                targetFile,
                "# Quickstart\n\nUse `docs/task-5-workflow-quickstart`, check `disk-space`, and `ask-user`.\n").ConfigureAwait(false);
            await RunGitAsync(root, ["add", "-A",]).ConfigureAwait(false);
            await RunGitAsync(root, ["commit", "-m", "docs",]).ConfigureAwait(false);
            var safeSha = (await RunGitAsync(root, ["rev-parse", "HEAD",]).ConfigureAwait(false)).Trim();

            var runner = new DeterministicTaskVerificationRunner();
            var safeOutcome = await runner.VerifyAsync(
                new TaskVerificationRequest(
                    Guid.NewGuid(), root, baseSha, safeSha, TaskWorkflowProfile.Documentation,
                    ["docs/development/workflow-quickstart.md",], null, null, RunScript: false),
                CancellationToken.None).ConfigureAwait(false);
            await Assert.That(safeOutcome.Passed).IsTrue();

            var fakeToken = $"ghp_{new string('A', 24)}";
            await File.WriteAllTextAsync(targetFile, $"# Leak\n\nToken: {fakeToken}\n").ConfigureAwait(false);
            await RunGitAsync(root, ["add", "-A",]).ConfigureAwait(false);
            await RunGitAsync(root, ["commit", "-m", "leak",]).ConfigureAwait(false);
            var leakSha = (await RunGitAsync(root, ["rev-parse", "HEAD",]).ConfigureAwait(false)).Trim();

            var leakOutcome = await runner.VerifyAsync(
                new TaskVerificationRequest(
                    Guid.NewGuid(), root, safeSha, leakSha, TaskWorkflowProfile.Documentation,
                    ["docs/development/workflow-quickstart.md",], null, null, RunScript: false),
                CancellationToken.None).ConfigureAwait(false);
            await Assert.That(leakOutcome.Passed).IsFalse();
        }
        finally
        {
            DeleteDirectoryForce(root);
        }
    }

    [Test]
    public async Task GitCommitFormatterAndWorktreeCommitRecordAgentAuthorAndTrailersAsync()
    {
        var runResult = new AgentRunResult(
            RuntimeKind.Codex, "gpt-6.2-sol", "high", "sess-42", "run-42",
            AgentRunStatus.Completed, false, "Updated guide.\n\nCOMMIT_MESSAGE: docs(workflow): add quick-start guide",
            [], null, new AgentTokenUsage(1000, 250, 50, 400, 1300));
        var identity = TaskGitCommitFormatter.CreateIdentity(AgentRole.Developer, runResult);
        var (commitMessage, cleanSummary) = TaskGitCommitFormatter.FormatCommit(
            runResult.FinalResponse, "docs(task-&5): fallback", "Author · Quickstart", 1,
            AgentRole.Developer, runResult, 12.3);

        await Assert.That(identity.AuthorName).IsEqualTo("DevAgents · Developer (Codex/gpt-6.2-sol)");
        await Assert.That(identity.AuthorEmail).IsEqualTo("agent.developer.codex@devagents.local");
        await Assert.That(cleanSummary).IsEqualTo("Updated guide.");
        await Assert.That(commitMessage).Contains("docs(workflow): add quick-start guide");
        await Assert.That(commitMessage).Contains("Agent-Role: Developer");
        await Assert.That(commitMessage).Contains("Agent-Tokens: input=1000 cached=400 output=250 thinking=50 total=1300");

        var root = Path.Combine(Path.GetTempPath(), $"devagents-commit-id-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            await RunGitAsync(root, ["init",]).ConfigureAwait(false);
            await RunGitAsync(root, ["config", "user.email", "test@local",]).ConfigureAwait(false);
            await RunGitAsync(root, ["config", "user.name", "Test",]).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(root, "README.md"), "# Repo\n").ConfigureAwait(false);
            await RunGitAsync(root, ["add", "-A",]).ConfigureAwait(false);
            await RunGitAsync(root, ["commit", "-m", "init",]).ConfigureAwait(false);

            var manager = new GitTaskWorktreeManager();
            var emptyResult = await manager.CommitCheckpointAsync(
                root, "should not commit", null, false, CancellationToken.None, identity).ConfigureAwait(false);
            await Assert.That(emptyResult.HasChanges).IsFalse();

            var docsDir = Path.Combine(root, "docs");
            Directory.CreateDirectory(docsDir);
            await File.WriteAllTextAsync(Path.Combine(docsDir, "guide.md"), "# Guide\n").ConfigureAwait(false);
            var commitResult = await manager.CommitCheckpointAsync(
                root, commitMessage, ["docs/guide.md",], true, CancellationToken.None, identity).ConfigureAwait(false);
            await Assert.That(commitResult.HasChanges).IsTrue();
            await Assert.That(commitResult.FrameViolation).IsNull();

            var show = await RunGitAsync(
                root, ["show", "-s", "--format=%an|%ae|%cn|%ce|%B", commitResult.CommitSha,]).ConfigureAwait(false);
            const string expectedIdent =
                "DevAgents · Developer (Codex/gpt-6.2-sol)|agent.developer.codex@devagents.local|"
                + "DevAgents Harness|harness@devagents.local";
            await Assert.That(show).Contains(expectedIdent);
            await Assert.That(show).Contains("Agent-Model: gpt-6.2-sol");
        }
        finally
        {
            DeleteDirectoryForce(root);
        }
    }

    [Test]
    public async Task PerProfileCreditsOveragePersistsIndependentlyAsync()
    {
        var fixture = new RuntimeFixture();
        using var service = fixture.CreateService();
        var state = await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(state.AllRuntimes.Count >= 1).IsTrue();
        var firstId = state.AllRuntimes[0].ProfileId!.Value;

        var updated = await service.SetProfileCreditsOverageAsync(firstId, true, CancellationToken.None).ConfigureAwait(false);
        var persisted = updated.Preference.Profiles?.First(p => p.Id == firstId);
        await Assert.That(persisted?.AllowCreditsOverage).IsTrue();

        var disabled = await service.SetProfileCreditsOverageAsync(firstId, false, CancellationToken.None).ConfigureAwait(false);
        var persistedOff = disabled.Preference.Profiles?.First(p => p.Id == firstId);
        await Assert.That(persistedOff?.AllowCreditsOverage).IsFalse();
    }

    [Test]
    public async Task TaskStatusDiagramAllEdgesHaveNoCollinearOverlapAsync()
    {
        var positions = Enum.GetValues<TaskDisplayStatus>()
            .Select(status =>
            {
                var pos = TaskStatusDiagramEdges.PositionOf(status);
                return (Status: status, Left: pos.X, Top: pos.Y,
                    Right: pos.X + TaskStatusDiagramEdges.NODE_WIDTH,
                    Bottom: pos.Y + TaskStatusDiagramEdges.NODE_HEIGHT);
            })
            .ToArray();

        var segments = new List<(string Edge, Point A, Point B)>();
        foreach (var (from, to) in TaskStatusDiagramEdges.AllTransitions)
        {
            var route = TaskStatusDiagramEdges.Route(from, to);
            await Assert.That(route.Count >= 2).IsTrue();
            for (var i = 0; i < route.Count - 1; i++)
            {
                var a = route[i];
                var b = route[i + 1];
                await Assert.That(a.X >= 0 && a.X <= TaskStatusDiagramEdges.CANVAS_WIDTH).IsTrue();
                await Assert.That(b.X >= 0 && b.X <= TaskStatusDiagramEdges.CANVAS_WIDTH).IsTrue();
                await Assert.That(a.Y >= 0 && a.Y <= TaskStatusDiagramEdges.CANVAS_HEIGHT).IsTrue();
                await Assert.That(b.Y >= 0 && b.Y <= TaskStatusDiagramEdges.CANVAS_HEIGHT).IsTrue();
                segments.Add(($"{from}->{to}", a, b));

                foreach (var rect in positions)
                {
                    if (rect.Status == from || rect.Status == to)
                    {
                        continue;
                    }

                    var minX = Math.Min(a.X, b.X);
                    var maxX = Math.Max(a.X, b.X);
                    var minY = Math.Min(a.Y, b.Y);
                    var maxY = Math.Max(a.Y, b.Y);
                    if (Math.Abs(a.X - b.X) < 0.01)
                    {
                        var insideX = a.X > rect.Left + 0.5 && a.X < rect.Right - 0.5;
                        var overlapsY = minY < rect.Bottom - 0.5 && maxY > rect.Top + 0.5;
                        await Assert.That(insideX && overlapsY).IsFalse();
                    }
                    else if (Math.Abs(a.Y - b.Y) < 0.01)
                    {
                        var insideY = a.Y > rect.Top + 0.5 && a.Y < rect.Bottom - 0.5;
                        var overlapsX = minX < rect.Right - 0.5 && maxX > rect.Left + 0.5;
                        await Assert.That(insideY && overlapsX).IsFalse();
                    }
                }
            }
        }

        for (var i = 0; i < segments.Count; i++)
        {
            for (var j = i + 1; j < segments.Count; j++)
            {
                if (segments[i].Edge == segments[j].Edge)
                {
                    continue;
                }

                var (a1, b1) = (segments[i].A, segments[i].B);
                var (a2, b2) = (segments[j].A, segments[j].B);
                if (Math.Abs(a1.X - b1.X) < 0.01 && Math.Abs(a2.X - b2.X) < 0.01 && Math.Abs(a1.X - a2.X) < 0.5)
                {
                    var overlap = Math.Min(Math.Max(a1.Y, b1.Y), Math.Max(a2.Y, b2.Y))
                        - Math.Max(Math.Min(a1.Y, b1.Y), Math.Min(a2.Y, b2.Y));
                    await Assert.That(overlap > 0.5).IsFalse();
                }
                else if (Math.Abs(a1.Y - b1.Y) < 0.01 && Math.Abs(a2.Y - b2.Y) < 0.01 && Math.Abs(a1.Y - a2.Y) < 0.5)
                {
                    var overlap = Math.Min(Math.Max(a1.X, b1.X), Math.Max(a2.X, b2.X))
                        - Math.Max(Math.Min(a1.X, b1.X), Math.Min(a2.X, b2.X));
                    await Assert.That(overlap > 0.5).IsFalse();
                }
            }
        }
    }

    [Test]
    public async Task TaskWorkflowDiagramSliceGroupEnclosesSliceNodesAsync()
    {
        WorkflowGuideNodeId[][] sliceNodesByProfile =
        [
            [WorkflowGuideNodeId.SliceTest, WorkflowGuideNodeId.SliceImplement, WorkflowGuideNodeId.SliceRefactor,],
            [WorkflowGuideNodeId.DocImplementation,],
            [WorkflowGuideNodeId.Investigation,],
        ];
        TaskWorkflowProfile[] profiles =
        [
            TaskWorkflowProfile.CodeTdd,
            TaskWorkflowProfile.Documentation,
            TaskWorkflowProfile.Investigation,
        ];

        for (var idx = 0; idx < profiles.Length; idx++)
        {
            var profile = profiles[idx];
            var box = TaskWorkflowDiagramEdges.SliceGroupBoundsFor(profile);
            foreach (var node in sliceNodesByProfile[idx])
            {
                var pos = TaskWorkflowDiagramEdges.PositionOf(profile, node);
                await Assert.That(pos.X >= box.X && pos.X + TaskWorkflowDiagramEdges.NODE_WIDTH <= box.Right).IsTrue();
                await Assert.That(pos.Y >= box.Y && pos.Y + TaskWorkflowDiagramEdges.NODE_HEIGHT <= box.Bottom).IsTrue();
            }
        }
    }

    [Test]
    public async Task WorkflowStageOrdersAttemptsChronologicallyAndMarksPendingRerunAsync()
    {
        var t1 = DateTimeOffset.UtcNow.AddMinutes(-3);
        var t2 = DateTimeOffset.UtcNow.AddMinutes(-2);
        var t3 = DateTimeOffset.UtcNow.AddMinutes(-1);
        var attempt1 = new TaskWorkflowAttempt(
            1, TaskWorkflowAttemptState.Failed, TaskWorkflowActor.Harness, t1, t1, null, "First fail", []);
        var attempt2 = new TaskWorkflowAttempt(
            2, TaskWorkflowAttemptState.Passed, TaskWorkflowActor.Harness, t2, t3, null, "Passed", []);
        var stage = new TaskWorkflowStage(10, "Verification", TaskWorkflowStageKind.Verification, [attempt1, attempt2,]);
        var item = new TaskWorkflowStageItem(stage, isPendingUpstreamRework: false);

        await Assert.That(item.AttemptHistory[0].Attempt.Number).IsEqualTo(1);
        await Assert.That(item.AttemptHistory[1].Attempt.Number).IsEqualTo(2);

        var failedStage = new TaskWorkflowStage(11, "Verification", TaskWorkflowStageKind.Verification, [attempt1,]);
        var pendingItem = new TaskWorkflowStageItem(failedStage, isPendingUpstreamRework: true);
        await Assert.That(pendingItem.DisplayState).IsEqualTo(TaskWorkflowStageDisplayState.PendingRerun);
    }

    [Test]
    public async Task ConcurrentTaskControlAndOpenDetailRefreshPreserveStateAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var taskService = new TaskPreparationService(
            fixture.Service,
            new FileTaskRepository(Path.Combine(fixture.Root, "task-state")),
            runtimeFixture.CreateWorkflow(runtime),
            TimeProvider.System);
        var task1 = await taskService.CreateManualTaskAsync(
            fixture.Root,
            projectStateId,
            project,
            new TaskCreateRequest(
                "Documentation",
                "Task A",
                "Objective",
                "Context",
                ["docs/a.md",],
                ["Keep relative links",],
                [new TaskCriterion("c1", "docs/a.md exists", "file exists", TaskCriterionKind.Outcome),],
                "development",
                "docs/a.md"),
            CancellationToken.None).ConfigureAwait(false);
        var task2 = await taskService.CreateManualTaskAsync(
            fixture.Root,
            projectStateId,
            project,
            new TaskCreateRequest(
                "Documentation",
                "Task B",
                "Objective B",
                "Context",
                ["docs/b.md",],
                ["Keep relative links",],
                [new TaskCriterion("c1", "docs/b.md exists", "file exists", TaskCriterionKind.Outcome),],
                "development",
                "docs/b.md"),
            CancellationToken.None).ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var browser = new WorkspaceBrowserViewModel(fixture.Service, tasks: taskService);
            await browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            await browser.LoadTaskDataForTestsAsync(reuse: true).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();

            var row1 = browser.ProjectTasks.Single(item => item.Task.Id == task1.Id);
            var row2 = browser.ProjectTasks.Single(item => item.Task.Id == task2.Id);
            browser.OpenTaskDetail(row1);
            await Assert.That(browser.IsTaskDetailOpen).IsTrue();
            await Assert.That(browser.SelectedTask?.Task.Id).IsEqualTo(task1.Id);
            await Assert.That(browser.CanValidateRow(row2)).IsTrue();

            // Simulate transient project refresh (IsStartupPreview -> fresh) while Task detail is open.
            var currentProject = browser.SelectedProject!;
            browser.SelectedProject = currentProject with { IsStartupPreview = true, };
            await Assert.That(browser.IsTaskDetailOpen).IsTrue();
            browser.SelectedProject = currentProject with { IsStartupPreview = false, };
            await Assert.That(browser.IsTaskDetailOpen).IsTrue();
            await browser.LoadTaskDataForTestsAsync(reuse: true).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();
            await Assert.That(browser.IsTaskDetailOpen).IsTrue();
            await Assert.That(browser.SelectedTask?.Task.Id).IsEqualTo(task1.Id);
            await Assert.That(browser.CanValidateRow(browser.ProjectTasks.Single(item => item.Task.Id == task2.Id))).IsTrue();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task AttemptAndStagePresentationEnsureMutualExclusivityAndLiveDurationAsync()
    {
        var start = DateTimeOffset.UtcNow.AddSeconds(-15);
        var runningAgent = new TaskWorkflowAttempt(
            1, TaskWorkflowAttemptState.Running, TaskWorkflowActor.Agent, start, null,
            null, "Executing.", [], RuntimeKind.Gemini, "gemini-4-neon", null, null, "low");
        var agentItem = new TaskWorkflowAttemptItem(runningAgent, totalAttempts: 1);

        await Assert.That(agentItem.IsAgentRunning).IsTrue();
        await Assert.That(agentItem.IsAgent).IsFalse();
        await Assert.That(agentItem.IsHarnessRunning).IsFalse();
        await Assert.That(agentItem.IsHarness).IsFalse();
        await Assert.That(agentItem.ShowAttemptNumber).IsFalse();
        await Assert.That(agentItem.DurationText).IsNotEmpty();

        var runningHarness = new TaskWorkflowAttempt(
            2, TaskWorkflowAttemptState.Running, TaskWorkflowActor.Harness, start, null,
            null, "Running deterministic verification.", []);
        var harnessItem = new TaskWorkflowAttemptItem(runningHarness, totalAttempts: 2);

        await Assert.That(harnessItem.IsHarnessRunning).IsTrue();
        await Assert.That(harnessItem.IsHarness).IsFalse();
        await Assert.That(harnessItem.IsAgentRunning).IsFalse();
        await Assert.That(harnessItem.IsAgent).IsFalse();
        await Assert.That(harnessItem.ShowAttemptNumber).IsTrue();

        agentItem.RefreshLiveDuration();
        await Assert.That(agentItem.DurationText).IsNotEmpty();

        var validationStage = new TaskWorkflowStage(
            1, "Completeness check", TaskWorkflowStageKind.Validation, []);
        var stageVm = new TaskWorkflowStageItem(validationStage, profile: TaskWorkflowProfile.Documentation);
        await Assert.That(stageVm.IsNotStarted).IsTrue();
        await Assert.That(stageVm.Icon).IsEqualTo(MaterialIconKind.ClipboardCheckOutline);
        await Assert.That(stageVm.AgentRoleLabel).IsNotEmpty();
    }

    [Test]
    public async Task GeminiBuildRunArgumentsIncludesResumeFlagWhenSessionIdProvidedAsync()
    {
        var req = new AgentRunRequest(
            "C:\\temp",
            "Continue",
            new RuntimePreference(RuntimeKind.Gemini, "gemini-4-neon"),
            "account-a",
            false,
            ResumeSessionId: "sess-abc-123");
        string? tempSchema = null;
        var geminiRuntime = new GeminiAgentRuntime(
            new GeminiRuntimeOptions(),
            new RuntimeTestClock(RuntimeFixture.ObservedAt));
        var args = geminiRuntime.BuildRunArguments(true, req, writable: true, ref tempSchema);

        await Assert.That(args).Contains("--resume");
        await Assert.That(args).Contains("sess-abc-123");
    }

    [Test]
    public async Task ReviewSliceReworkDefersDeliveryAndResumesAuthorAndReviewSessionsAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        Directory.CreateDirectory(fixture.Checkout);
        await File.WriteAllTextAsync(Path.Combine(fixture.Checkout, "README.md"), "# Test Repo\n").ConfigureAwait(false);
        await RunGitAsync(fixture.Checkout, ["init", "-b", "main",]).ConfigureAwait(false);
        await RunGitAsync(fixture.Checkout, ["config", "user.email", "test@local",]).ConfigureAwait(false);
        await RunGitAsync(fixture.Checkout, ["config", "user.name", "Test",]).ConfigureAwait(false);
        await RunGitAsync(fixture.Checkout, ["add", "README.md",]).ConfigureAwait(false);
        await RunGitAsync(fixture.Checkout, ["commit", "-m", "init",]).ConfigureAwait(false);

        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var runtimeFixture = new RuntimeFixture();
        var store = new FileTaskRepository();
        var authorPrompts = new List<AgentRunRequest>();
        var reviewPrompts = new List<AgentRunRequest>();
        var authorRound = 0;
        var reviewRound = 0;
        var sawDeliveryBeforeApproval = false;

        runtimeFixture.RunHook = async (req, ct) =>
        {
            if (req.Prompt.Contains("Task Completeness Validation", StringComparison.OrdinalIgnoreCase))
            {
                return new AgentRunResult(
                    RuntimeKind.Codex, "model-a", "low", "val-sess", "val-run",
                    AgentRunStatus.Completed, false, "{\"isComplete\":true,\"summary\":\"Complete\",\"issues\":[]}",
                    [], null);
            }

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                reviewPrompts.Add(req);
                reviewRound++;
                if (reviewRound == 1)
                {
                    var midSnap = await store.ReadAsync(projectStateId, project, fixture.Checkout, ct).ConfigureAwait(false);
                    var midStages = midSnap.Tasks.Single().WorkflowRevisions?[^1].Stages ?? [];
                    sawDeliveryBeforeApproval = midStages.Any(s => s.Kind == TaskWorkflowStageKind.Delivery);
                }

                var json = reviewRound == 1
                    ? "{\"verdict\":\"SliceRework\",\"summary\":\"Fix wording\","
                        + "\"findings\":[{\"severity\":\"Major\",\"filePath\":\"docs/guide.md\",\"summary\":\"Add pause section\"}]}"
                    : "{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}";
                return new AgentRunResult(
                    RuntimeKind.Codex, "model-a", "high", "rev-sess-1", $"rev-run-{reviewRound}",
                    AgentRunStatus.Completed, false, json, [], null);
            }

            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "Doc plan",
                ["docs/guide.md",],
                [new TaskWorkflowSlicePlanPayload("Author guide", "Write docs/guide.md", ["c1",], ["docs/guide.md",]),]);
            var planJson = JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload);
            return new AgentRunResult(
                RuntimeKind.Codex, "model-a", "high", "plan-sess-1", "plan-run-1",
                AgentRunStatus.Completed, false, planJson, [], null);
        };

        runtimeFixture.WriteRunHook = async (req, ct) =>
        {
            authorPrompts.Add(req);
            authorRound++;
            var guidePath = Path.Combine(req.WorkingDirectory, "docs", "guide.md");
            Directory.CreateDirectory(Path.GetDirectoryName(guidePath)!);
            var body = authorRound == 1
                ? "# Guide\n\nInitial draft.\n"
                : "# Guide\n\nInitial draft.\n\n## Pause and Resume\n\nSupported.\n";
            await File.WriteAllTextAsync(guidePath, body, ct).ConfigureAwait(false);
            return new AgentRunResult(
                RuntimeKind.Codex, "model-a", "high", "author-sess-1", $"author-run-{authorRound}",
                AgentRunStatus.Completed, false, "Updated guide.", [], null);
        };

        using var runtime = runtimeFixture.CreateService();
        await runtime.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        var agents = runtimeFixture.CreateWorkflow(runtime);
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, new GitTaskWorktreeManager(), new DeterministicTaskVerificationRunner(), TimeProvider.System);
        var tasks = new TaskPreparationService(
            fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var created = await tasks.CreateManualTaskAsync(
            fixture.Root,
            projectStateId,
            project,
            new TaskCreateRequest(
                "Documentation",
                "Guide",
                "Write guide",
                "Context",
                ["docs/guide.md",],
                ["Keep links",],
                [new TaskCriterion("c1", "docs/guide.md exists", "file exists", TaskCriterionKind.Outcome),],
                "main",
                "Deliver"),
            CancellationToken.None).ConfigureAwait(false);
        await tasks.ValidateTaskAsync(fixture.Root, projectStateId, project, created.Id, CancellationToken.None).ConfigureAwait(false);
        await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);

        await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();

        var snapshot = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var finalTask = snapshot.Tasks.Single(t => t.Id == created.Id);
        await Assert.That(finalTask.IsDone).IsTrue();
        await Assert.That(finalTask.Delivery).IsNotNull();
        await Assert.That(finalTask.WorkflowRevisions?[^1].Stages
            .Any(s => s.Kind == TaskWorkflowStageKind.Delivery)).IsFalse();
        await Assert.That(sawDeliveryBeforeApproval).IsFalse();
        await Assert.That(authorRound).IsEqualTo(2);
        await Assert.That(reviewRound).IsEqualTo(2);
        await Assert.That(authorPrompts[1].ResumeSessionId).IsEqualTo("author-sess-1");
        await Assert.That(authorPrompts[1].Prompt).Contains("Add pause section");
        await Assert.That(reviewPrompts[1].ResumeSessionId).IsEqualTo("rev-sess-1");
        await Assert.That(runtimeFixture.ArchivedSessions).Contains("author-sess-1");
        await Assert.That(runtimeFixture.ArchivedSessions).Contains("rev-sess-1");
    }

    [Test]
    public async Task TaskListRowUsesFlatTitleButtonAndReconcilesInPlaceByKeyAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var row = new DevAgents.Desktop.Views.TaskListRow();
            var button = Avalonia.Controls.NameScopeExtensions.Find<Avalonia.Controls.Button>(
                row, "TaskTitleButton");
            var title = Avalonia.Controls.NameScopeExtensions.Find<DevAgents.Desktop.Views.MarkdownTitle>(
                row, "TaskListTitle");
            await Assert.That(button).IsNotNull();
            await Assert.That(title).IsNotNull();
            await Assert.That(button!.Classes.Contains("issueTitle")).IsTrue();
            await Assert.That(DevAgents.Desktop.Services.TrimmedTextTooltip.GetAutoText(title!)).IsFalse();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);

        var def1 = new TaskDefinition(
            1, "Documentation", "First task", "Objective", "Context", [], [], [], "main", "Deliver", [], [], "abc1234");
        var def2 = new TaskDefinition(
            1, "Documentation", "Second task", "Objective", "Context", [], [], [], "main", "Deliver", [], [], "abc1234");
        var row1 = new TaskOverview(new PreparedTask(1, [def1,]), PreparedTaskStatus.Ready, null);
        var row2 = new TaskOverview(new PreparedTask(2, [def2,]), PreparedTaskStatus.Ready, null);
        var updatedRow1 = new TaskOverview(new PreparedTask(1, [def1,]), PreparedTaskStatus.Delivering, "Queued");

        var collection = new System.Collections.ObjectModel.ObservableCollection<TaskOverview>() { row1, row2, };
        DevAgents.Desktop.Services.WorkspaceNavigationBuilder.ReconcileByKey(
            collection,
            [updatedRow1, row2,],
            item => (item.Task.Id, item.Task.PreviewNumber));

        await Assert.That(collection.Count).IsEqualTo(2);
        await Assert.That(collection[0]).IsSameReferenceAs(updatedRow1);
        await Assert.That(collection[1]).IsSameReferenceAs(row2);
    }

    [Test]
    public async Task TaskDetailRendersHumanReplyBubbleAndNeedsInputComposerAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var humanAttempt = new TaskWorkflowAttempt(
            2,
            TaskWorkflowAttemptState.ChangesRequested,
            TaskWorkflowActor.Human,
            now,
            now,
            "abc1234",
            "Prefer this task's behavior",
            []);
        var item = new DevAgents.Desktop.ViewModels.TaskWorkflowAttemptItem(humanAttempt, totalAttempts: 2);
        await Assert.That(item.IsHuman).IsTrue();
        await Assert.That(item.IsAgent).IsFalse();
        await Assert.That(item.IsHarness).IsFalse();
        await Assert.That(item.SummaryText).IsEqualTo("Prefer this task's behavior");

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var view = new DevAgents.Desktop.Views.TaskDetailView();
            var composer = Avalonia.Controls.NameScopeExtensions.Find<Avalonia.Controls.Border>(
                view, "WorkflowNeedsInputComposer");
            var inputBox = Avalonia.Controls.NameScopeExtensions.Find<DevAgents.Desktop.Controls.MarkdownEditableField>(
                view, "WorkflowNeedsInputBox");
            var sendButton = Avalonia.Controls.NameScopeExtensions.Find<Avalonia.Controls.Button>(
                view, "WorkflowNeedsInputSendButton");
            await Assert.That(composer).IsNotNull();
            await Assert.That(inputBox).IsNotNull();
            await Assert.That(sendButton).IsNotNull();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task CanonicalStageTitlesMatchWorkflowGuideAndPreserveSliceContextAsync()
    {
        var docStage = new TaskWorkflowStage(1, "Freeform Author · Guide", TaskWorkflowStageKind.Implementation, []);
        var docVm = new TaskWorkflowStageItem(docStage, profile: TaskWorkflowProfile.Documentation, sliceContext: "Slice 1: Guide");
        await Assert.That(docVm.DisplayTitle).IsEqualTo(DevAgents.Desktop.Localization.Tasks.WorkflowNodeDocImplement);
        await Assert.That(docVm.Icon).IsEqualTo(MaterialIconKind.FileDocumentEditOutline);
        await Assert.That(docVm.HasSliceContext).IsTrue();
        await Assert.That(docVm.SliceContext).IsEqualTo("Slice 1: Guide");

        var reviewStage = new TaskWorkflowStage(2, "Custom Review Name", TaskWorkflowStageKind.Review, []);
        var reviewVm = new TaskWorkflowStageItem(reviewStage, profile: TaskWorkflowProfile.CodeTdd);
        await Assert.That(reviewVm.DisplayTitle).IsEqualTo(DevAgents.Desktop.Localization.Tasks.WorkflowNodeReview);
        await Assert.That(reviewVm.Icon).IsEqualTo(MaterialIconKind.EyeCheckOutline);
        await Assert.That(reviewVm.HasSliceContext).IsFalse();

        var verifyStage = new TaskWorkflowStage(3, "Custom Verify", TaskWorkflowStageKind.Verification, []);
        var verifyVm = new TaskWorkflowStageItem(verifyStage, profile: TaskWorkflowProfile.CodeTdd);
        await Assert.That(verifyVm.DisplayTitle).IsEqualTo(DevAgents.Desktop.Localization.Tasks.WorkflowNodeVerification);
        await Assert.That(verifyVm.Icon).IsEqualTo(MaterialIconKind.ShieldCheckOutline);
    }

    [Test]
    public async Task ReviewChangesRequestedUsesWarningStateAndPendingRerunAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var attempt = new TaskWorkflowAttempt(
            1, TaskWorkflowAttemptState.ChangesRequested, TaskWorkflowActor.Agent, now, now,
            "abc1234", "Please clarify pause section.", []);
        var stage = new TaskWorkflowStage(4, "Review", TaskWorkflowStageKind.Review, [attempt,]);

        var stageVm = new TaskWorkflowStageItem(stage, isPendingUpstreamRework: false, profile: TaskWorkflowProfile.Documentation);
        await Assert.That(stageVm.DisplayState).IsEqualTo(TaskWorkflowStageDisplayState.ChangesRequested);
        await Assert.That(stageVm.OutcomeHeader).IsEqualTo(DevAgents.Desktop.Localization.Tasks.StageOutcomeReviewFeedback);

        var pendingVm = new TaskWorkflowStageItem(stage, isPendingUpstreamRework: true, profile: TaskWorkflowProfile.Documentation);
        await Assert.That(pendingVm.DisplayState).IsEqualTo(TaskWorkflowStageDisplayState.PendingRerun);

        var task = new PreparedTask(
            1,
            [
                new TaskDefinition(
                    1, "Documentation", "Guide", "Write guide", "Ctx", ["docs/guide.md",], [],
                    [new TaskCriterion("c1", "Guide exists", "Exists", TaskCriterionKind.Outcome),],
                    "main", "docs/task-1-guide", [], [], "docs/guide.md", IsManual: true),
            ],
            QueueOrder: 1,
            ControlHistory: [new TaskControlEvent(TaskControlAction.Start, now, 1),],
            WorkflowRevisions: [new TaskWorkflowRevision(1, 1, [stage,], [], TaskWorkflowProfile.Documentation),]);
        await Assert.That(TaskStatusPresentation.Resolve(task)).IsEqualTo(TaskDisplayStatus.Queued);

        var reply = attempt with { Actor = TaskWorkflowActor.Human, Summary = "Retry", };
        var waiting = stage with { Attempts = [reply,], };
        task = task with { WorkflowRevisions = [new TaskWorkflowRevision(1, 1, [waiting,], [], TaskWorkflowProfile.Documentation),], };
        using var workflow = new TaskWorkflowViewModel(() => new(task, PreparedTaskStatus.Ready, null), () => task.Current, () => true);
        workflow.RefreshPresentation();
        await Assert.That(workflow.IsWaitingForReply).IsTrue();
        workflow.SelectedWorkflowStage = stageVm;
        await Assert.That(workflow.IsWaitingForReply).IsFalse();
        task = task with { ControlHistory = [.. task.ControlHistory!, new(TaskControlAction.Pause, now, 1),], };
        workflow.RefreshPresentation();
        await Assert.That(workflow.IsWaitingForReply).IsFalse();
    }

    [Test]
    public async Task CoordinatorEnforcesAndDynamicallyUpdatesMaxConcurrentTasksAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        Directory.CreateDirectory(fixture.Checkout);
        await File.WriteAllTextAsync(Path.Combine(fixture.Checkout, "README.md"), "# Test Repo\n").ConfigureAwait(false);
        await RunGitAsync(fixture.Checkout, ["init", "-b", "main",]).ConfigureAwait(false);
        await RunGitAsync(fixture.Checkout, ["config", "user.email", "test@local",]).ConfigureAwait(false);
        await RunGitAsync(fixture.Checkout, ["config", "user.name", "Test",]).ConfigureAwait(false);
        await RunGitAsync(fixture.Checkout, ["add", "README.md",]).ConfigureAwait(false);
        await RunGitAsync(fixture.Checkout, ["commit", "-m", "init",]).ConfigureAwait(false);

        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var runtimeFixture = new RuntimeFixture() { Preference = new(RuntimeKind.Codex, MaxConcurrentTasks: 1), };
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var concurrentCount = 0;
        var maxObservedConcurrent = 0;

        runtimeFixture.RunHook = async (req, ct) =>
        {
            if (req.Prompt.Contains("Task Completeness Validation", StringComparison.OrdinalIgnoreCase))
            {
                return new AgentRunResult(
                    RuntimeKind.Codex, "model-a", "low", "val-s", "val-r",
                    AgentRunStatus.Completed, false, "{\"isComplete\":true,\"summary\":\"Ok\",\"issues\":[]}", [], null);
            }

            var current = Interlocked.Increment(ref concurrentCount);
            if (current > maxObservedConcurrent)
            {
                maxObservedConcurrent = current;
            }

            if (req.Prompt.Contains("Task One", StringComparison.Ordinal))
            {
                firstEntered.TrySetResult();
                await releaseFirst.Task.WaitAsync(ct).ConfigureAwait(false);
            }
            else
            {
                secondEntered.TrySetResult();
            }

            Interlocked.Decrement(ref concurrentCount);
            var plan = new TaskWorkflowPlanPayload(
                "Documentation", "Plan", ["docs/a.md",],
                [new TaskWorkflowSlicePlanPayload("Slice", "Write", ["c1",], ["docs/a.md",]),]);
            return new AgentRunResult(
                RuntimeKind.Codex, "model-a", "high", "plan-s", "plan-r",
                AgentRunStatus.Completed, false,
                JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload), [], null);
        };

        using var runtime = runtimeFixture.CreateService();
        await runtime.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, new GitTaskWorktreeManager(),
            new DeterministicTaskVerificationRunner(), TimeProvider.System, runtime: runtime);
        var tasks = new TaskPreparationService(
            fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var t1 = await tasks.CreateManualTaskAsync(fixture.Root, projectStateId, project, new TaskCreateRequest(
            "Documentation", "Task One", "Obj", "Ctx", ["docs/a.md",], [],
            [new TaskCriterion("c1", "A", "A", TaskCriterionKind.Outcome),], "main", "Deliver"), CancellationToken.None)
            .ConfigureAwait(false);
        var t2 = await tasks.CreateManualTaskAsync(fixture.Root, projectStateId, project, new TaskCreateRequest(
            "Documentation", "Task Two", "Obj", "Ctx", ["docs/b.md",], [],
            [new TaskCriterion("c1", "B", "B", TaskCriterionKind.Outcome),], "main", "Deliver"), CancellationToken.None)
            .ConfigureAwait(false);
        await tasks.ValidateTaskAsync(fixture.Root, projectStateId, project, t1.Id, CancellationToken.None).ConfigureAwait(false);
        await tasks.ValidateTaskAsync(fixture.Root, projectStateId, project, t2.Id, CancellationToken.None).ConfigureAwait(false);

        await tasks.ControlAsync(project, t1.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await tasks.ControlAsync(project, t2.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);

        await Task.Delay(250).ConfigureAwait(false);
        await Assert.That(secondEntered.Task.IsCompleted).IsFalse();
        await Assert.That(tasks.IsTaskRunning(projectStateId, t1.Id)).IsTrue();
        await Assert.That(tasks.IsTaskRunning(projectStateId, t2.Id)).IsFalse();
        await Assert.That(maxObservedConcurrent).IsEqualTo(1);

        await tasks.ControlAsync(project, t2.Id, TaskControlAction.Pause, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await Assert.That(coordinator.IsRunning(projectStateId, t2.Id)).IsFalse();
        await tasks.ControlAsync(project, t2.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(secondEntered.Task.IsCompleted).IsFalse();

        await runtime.SetPreferenceAsync(
            new RuntimePreference(RuntimeKind.Codex, MaxConcurrentTasks: 2), CancellationToken.None)
            .ConfigureAwait(false);
        await secondEntered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        releaseFirst.TrySetResult();
        await tasks.ControlAsync(project, t1.Id, TaskControlAction.Cancel, CancellationToken.None).ConfigureAwait(false);
        await tasks.ControlAsync(project, t2.Id, TaskControlAction.Cancel, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task RuntimesDistinguishTransientDisconnectsFromPermanentErrorsAsync()
    {
        await Assert.That(CodexAgentRuntime.IsTransientDisconnect(new IOException("Connection reset"))).IsTrue();
        await Assert.That(CodexAgentRuntime.IsTransientDisconnect(new TimeoutException("Timed out"))).IsTrue();
        await Assert.That(CodexAgentRuntime.IsTransientDisconnect(new FileNotFoundException("codex.exe"))).IsFalse();
        await Assert.That(CodexAgentRuntime.IsTransientDisconnectDiagnostic("Stream disconnected before completion")).IsTrue();
        await Assert.That(CodexAgentRuntime.IsTransientDisconnectDiagnostic("Invalid schema for response_format")).IsFalse();
        await Assert.That(CodexAgentRuntime.IsTransientDisconnectDiagnostic("usageLimitExceeded")).IsFalse();

        await Assert.That(GeminiAgentRuntime.IsTransientDisconnect(new TimeoutException("Timed out"))).IsTrue();
        await Assert.That(GeminiAgentRuntime.IsTransientDisconnect(new FileNotFoundException("agy"))).IsFalse();
        await Assert.That(GeminiAgentRuntime.IsTransientDisconnectDiagnostic("503 Service Unavailable", null)).IsTrue();
        await Assert.That(GeminiAgentRuntime.IsTransientDisconnectDiagnostic("Sign in required", null)).IsFalse();
    }

    private static async Task<string> RunGitAsync(string workingDirectory, string[] args)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        using var process = Process.Start(info)!;
        var stdout = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        var stderr = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await process.WaitForExitAsync().ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr}");
        }

        return stdout;
    }

    private static void DeleteDirectoryForce(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (var entry in Directory.EnumerateFileSystemEntries(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(entry, FileAttributes.Normal);
        }

        Directory.Delete(path, true);
    }
}