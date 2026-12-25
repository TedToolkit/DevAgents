// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowExecutionTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Text.Json;

using DevAgents.Agents.Evaluators;
using DevAgents.Agents.Planning;
using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests;

internal sealed class TaskWorkflowExecutionTests
{
    [Test]
    public async Task ProfileClassifierInfersExpectedProfilesWithoutAiAsync()
    {
        var docDef = CreateDefinition(kind: "Documentation", scope: ["docs/guide.md",]);
        var docByScope = CreateDefinition(kind: "Task", scope: ["README.md", "docs/notes.md",]);
        var researchDef = CreateDefinition(kind: "Investigation", scope: ["src/Core.cs",]);
        var codeDef = CreateDefinition(kind: "Development", scope: ["src/Service.cs", "docs/notes.md",]);

        await Assert.That(TaskWorkflowProfileClassifier.InferDefault(docDef)).IsEqualTo(TaskWorkflowProfile.Documentation);
        await Assert.That(TaskWorkflowProfileClassifier.InferDefault(docByScope)).IsEqualTo(TaskWorkflowProfile.Documentation);
        await Assert.That(TaskWorkflowProfileClassifier.InferDefault(researchDef)).IsEqualTo(TaskWorkflowProfile.Investigation);
        await Assert.That(TaskWorkflowProfileClassifier.InferDefault(codeDef)).IsEqualTo(TaskWorkflowProfile.CodeTdd);
    }

    [Test]
    public async Task FailureDigestExtractorExtractsHighSignalLinesWithinLimitsAsync()
    {
        var stdout = string.Join('\n', Enumerable.Range(1, 100).Select(i => $"info line {i}"))
            + "\nerror CS1002: ; expected\nbroken link in `docs/a.md` line 3: `missing.md` not found.\n";
        var digest = FailureDigestExtractor.Extract(stdout, null, maxLines: 5, maxChars: 500);

        await Assert.That(digest.Contains("error CS1002", StringComparison.Ordinal)).IsTrue();
        await Assert.That(digest.Contains("broken link", StringComparison.Ordinal)).IsTrue();
        await Assert.That(digest.Contains("info line 1", StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    public async Task AgentEffectPolicyEnforcesMonotonicAttenuationAndFrameAsync()
    {
        const AgentEffect full = AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode
            | AgentEffect.WriteWorktreeCode | AgentEffect.HostCredentialAccess;

        var effective = AgentEffectPolicy.Intersect(
            full,
            full,
            AgentEffect.ReadRepositoryRevision | AgentEffect.WriteWorktreeCode,
            suspended: AgentEffect.None);
        await Assert.That((effective & AgentEffect.HostCredentialAccess) == 0).IsTrue();
        await Assert.That((effective & AgentEffect.WriteWorktreeCode) != 0).IsTrue();

        var suspended = AgentEffectPolicy.Intersect(
            full, full, full, suspended: AgentEffect.WriteWorktreeCode);
        await Assert.That((suspended & AgentEffect.WriteWorktreeCode) == 0).IsTrue();

        var threw = false;
        try
        {
            AgentEffectPolicy.ValidateFrame(AgentEffect.WriteWorktreeCode, readOnlyFrame: true);
        }
        catch (InvalidOperationException)
        {
            threw = true;
        }

        await Assert.That(threw).IsTrue();
    }

    [Test]
    public async Task DocumentationWorkflowExecutesInIsolatedWorktreeAndValidatesBeforePlanningAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var runtimeFixture = new RuntimeFixture();
        var planCalls = 0;
        var writeCalls = 0;
        runtimeFixture.RunHook = (_, _) =>
        {
            planCalls++;
            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "Single doc slice",
                ["docs/guide.md",],
                [new TaskWorkflowSlicePlanPayload("Author guide", "Write docs/guide.md", ["c1",], ["docs/guide.md",]),]);
            var planJson = JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload);
            return Task.FromResult(CompletedResult(planJson));
        };
        runtimeFixture.WriteRunHook = async (request, ct) =>
        {
            writeCalls++;
            var docPath = Path.Combine(request.WorkingDirectory, "docs", "guide.md");
            Directory.CreateDirectory(Path.GetDirectoryName(docPath)!);
            await File.WriteAllTextAsync(docPath, "# Guide\n\nSee [README](../README.md).\n", ct).ConfigureAwait(false);
            return CompletedResult("Updated docs/guide.md.");
        };

        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        var worktrees = new GitTaskWorktreeManager();
        var verifier = new DeterministicTaskVerificationRunner();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, worktrees, verifier, TimeProvider.System);
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var created = await tasks.CreateManualTaskAsync(
            fixture.Root,
            projectStateId,
            project,
            new TaskCreateRequest(
                "Documentation",
                "Write guide",
                "Create user guide",
                "Repository documentation update.",
                ["docs/guide.md",],
                ["Keep concise",],
                [
                    new TaskCriterion("c1", "docs/guide.md exists with valid links", "Markdown link check passes",
                        TaskCriterionKind.Outcome),
                ],
                "main",
                "Updated docs/guide.md"),
            CancellationToken.None).ConfigureAwait(false);

        // Incomplete/manual task must first pass Validation (NeedsConfirmation -> blocks if missing, or passes if complete).
        // Make it validated via ValidateTaskAsync so it has a Passed validation attempt.
        runtimeFixture.RunHook = (req, _) =>
        {
            if (req.Prompt.Contains("Task Completeness", StringComparison.OrdinalIgnoreCase)
                || req.Prompt.Contains("Validate", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"isComplete\":true,\"summary\":\"Complete\",\"issues\":[]}"));
            }

            planCalls++;
            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "Single doc slice",
                ["docs/guide.md",],
                [new TaskWorkflowSlicePlanPayload("Author guide", "Write docs/guide.md", ["c1",], ["docs/guide.md",]),]);
            var planJson = JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload);
            return Task.FromResult(CompletedResult(planJson));
        };

        var validation = await tasks.ValidateTaskAsync(fixture.Root, projectStateId, project, created.Id, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(validation.IsComplete).IsTrue();

        await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();

        var loaded = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var finalTask = loaded.Tasks.Single(t => t.Id == created.Id);
        var latestRev = finalTask.WorkflowRevisions![^1];
        var planningStage = latestRev.Stages.FirstOrDefault(s => s.Kind == TaskWorkflowStageKind.Planning);
        var lastAttempt = planningStage is { Attempts.Count: > 0, } ? planningStage.Attempts[^1] : null;
        await Assert.That(lastAttempt?.Summary ?? "").IsNotEqualTo("");
        await Assert.That(lastAttempt?.State).IsEqualTo(TaskWorkflowAttemptState.Passed);

        await Assert.That(planCalls).IsEqualTo(1);
        await Assert.That(writeCalls).IsEqualTo(1);
        await Assert.That(latestRev.Profile).IsEqualTo(TaskWorkflowProfile.Documentation);
        await Assert.That(latestRev.Stages.Single(s => s.Kind == TaskWorkflowStageKind.Verification).Attempts[^1].State)
            .IsEqualTo(TaskWorkflowAttemptState.Passed);
        await Assert.That(File.Exists(Path.Combine(fixture.Checkout, "docs", "guide.md"))).IsFalse();
        var worktreeGuidePath = Path.Combine(
            fixture.Checkout, ".devagents", "worktrees", $"task-{created.Id}", "docs", "guide.md");
        await Assert.That(File.Exists(worktreeGuidePath)).IsTrue();
    }

    [Test]
    public async Task MidStagePauseExportsWipPatchAndResumeSkipsPassedStagesAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var runtimeFixture = new RuntimeFixture();
        var planCalls = 0;
        var enteredWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowWriteFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writeAttempt = 0;

        runtimeFixture.RunHook = (req, _) =>
        {
            if (req.Prompt.Contains("Task Completeness Validation", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"isComplete\":true,\"summary\":\"Complete\",\"issues\":[]}"));
            }

            planCalls++;
            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "Doc plan",
                ["docs/guide.md",],
                [new TaskWorkflowSlicePlanPayload("Author guide", "Write docs/guide.md", ["c1",], ["docs/guide.md",]),]);
            var planJson = JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload);
            return Task.FromResult(CompletedResult(planJson));
        };
        runtimeFixture.WriteRunHook = async (request, ct) =>
        {
            writeAttempt++;
            var docPath = Path.Combine(request.WorkingDirectory, "docs", "guide.md");
            Directory.CreateDirectory(Path.GetDirectoryName(docPath)!);
            if (writeAttempt == 1)
            {
                await File.WriteAllTextAsync(docPath, "# Draft WIP\n", ct).ConfigureAwait(false);
                enteredWrite.TrySetResult();
                await allowWriteFinish.Task.WaitAsync(ct).ConfigureAwait(false);
            }

            await File.WriteAllTextAsync(docPath, "# Final Guide\n\nSee [README](../README.md).\n", ct).ConfigureAwait(false);
            return CompletedResult("Completed final guide.");
        };

        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        var worktrees = new GitTaskWorktreeManager();
        var verifier = new DeterministicTaskVerificationRunner();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, worktrees, verifier, TimeProvider.System);
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var created = await CreateAndValidateManualDocTaskAsync(tasks, fixture.Root, projectStateId, project).ConfigureAwait(false);
        await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await enteredWrite.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

        await tasks.ControlAsync(project, created.Id, TaskControlAction.Pause, CancellationToken.None).ConfigureAwait(false);

        var pausedData = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var pausedTask = pausedData.Tasks.Single(t => t.Id == created.Id);
        var pausedSliceStage = pausedTask.WorkflowRevisions![^1].Slices[0].Stages[0];
        await Assert.That(pausedSliceStage.Attempts[^1].State).IsEqualTo(TaskWorkflowAttemptState.Interrupted);
        var wipPatchPath = Path.Combine(fixture.Checkout, ".devagents", "tasks", "runs", $"task-{created.Id}-wip.patch");
        await Assert.That(File.Exists(wipPatchPath)).IsTrue();
        var worktreeGuidePath = Path.Combine(
            fixture.Checkout, ".devagents", "worktrees", $"task-{created.Id}", "docs", "guide.md");
        await Assert.That(File.Exists(worktreeGuidePath)).IsFalse();

        // Resume and verify Planning is NOT re-run, and slice finishes cleanly.
        await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();

        var resumedData = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var resumedTask = resumedData.Tasks.Single(t => t.Id == created.Id);
        await Assert.That(planCalls).IsEqualTo(1);
        var verification = resumedTask.WorkflowRevisions![^1].Stages
            .Single(s => s.Kind == TaskWorkflowStageKind.Verification);
        await Assert.That(verification.Attempts[^1].State).IsEqualTo(TaskWorkflowAttemptState.Passed);
    }

    [Test]
    public async Task EditingDefinitionWhilePausedCreatesNewWorkflowRevisionAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var runtimeFixture = new RuntimeFixture();
        var enteredWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var planCalls = 0;

        runtimeFixture.RunHook = (req, _) =>
        {
            if (req.Prompt.Contains("Task Completeness Validation", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"isComplete\":true,\"summary\":\"Complete\",\"issues\":[]}"));
            }

            planCalls++;
            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                $"Plan {planCalls}",
                ["docs/guide.md",],
                [new TaskWorkflowSlicePlanPayload("Author guide", "Write docs/guide.md", ["c1",], ["docs/guide.md",]),]);
            var planJson = JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload);
            return Task.FromResult(CompletedResult(planJson));
        };
        runtimeFixture.WriteRunHook = async (request, ct) =>
        {
            if (planCalls == 1)
            {
                enteredWrite.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            }

            var docPath = Path.Combine(request.WorkingDirectory, "docs", "guide.md");
            Directory.CreateDirectory(Path.GetDirectoryName(docPath)!);
            await File.WriteAllTextAsync(docPath, "# Updated Guide\n", ct).ConfigureAwait(false);
            return CompletedResult("Updated after edit.");
        };

        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, new GitTaskWorktreeManager(), new DeterministicTaskVerificationRunner(), TimeProvider.System);
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var created = await CreateAndValidateManualDocTaskAsync(tasks, fixture.Root, projectStateId, project).ConfigureAwait(false);
        await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await enteredWrite.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await tasks.ControlAsync(project, created.Id, TaskControlAction.Pause, CancellationToken.None).ConfigureAwait(false);

        await tasks.EditDefinitionAsync(
            fixture.Root,
            projectStateId,
            project,
            created.Id,
            created.Current.Revision,
            new TaskDefinitionEdit("Write updated guide", "Updated objective", "Updated repository documentation.",
                ["docs/guide.md",], ["Keep concise",],
                created.Current.AcceptanceCriteria, "Updated deliverable"),
            CancellationToken.None).ConfigureAwait(false);
        await tasks.ValidateTaskAsync(fixture.Root, projectStateId, project, created.Id, CancellationToken.None).ConfigureAwait(false);

        await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();

        var finalData = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var finalTask = finalData.Tasks.Single(t => t.Id == created.Id);
        await Assert.That(finalTask.WorkflowRevisions!.Any(r => r.DefinitionRevision == 1)).IsTrue();
        await Assert.That(finalTask.WorkflowRevisions!.Any(r => r.DefinitionRevision == 2)).IsTrue();
        await Assert.That(planCalls).IsEqualTo(2);
    }

    [Test]
    public async Task BrokenMarkdownLinkTriggersBoundedReworkAndPassesOnFixAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var runtimeFixture = new RuntimeFixture();
        var attempt = 0;
        var sawFailureDigest = false;

        runtimeFixture.RunHook = (req, _) =>
        {
            if (req.Prompt.Contains("Task Completeness Validation", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"isComplete\":true,\"summary\":\"Complete\",\"issues\":[]}"));
            }

            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "Doc plan",
                ["docs/guide.md",],
                [new TaskWorkflowSlicePlanPayload("Author guide", "Write docs/guide.md", ["c1",], ["docs/guide.md",]),]);
            var planJson = JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload);
            return Task.FromResult(CompletedResult(planJson));
        };
        runtimeFixture.WriteRunHook = async (request, ct) =>
        {
            attempt++;
            var docPath = Path.Combine(request.WorkingDirectory, "docs", "guide.md");
            Directory.CreateDirectory(Path.GetDirectoryName(docPath)!);
            if (attempt == 1)
            {
                await File.WriteAllTextAsync(docPath, "# Guide\n\nBroken [link](does-not-exist.md).\n", ct).ConfigureAwait(false);
                return CompletedResult("First attempt.");
            }

            sawFailureDigest = request.Prompt.Contains("broken link", StringComparison.OrdinalIgnoreCase);
            await File.WriteAllTextAsync(docPath, "# Guide\n\nValid [README](../README.md).\n", ct).ConfigureAwait(false);
            return CompletedResult("Fixed link.");
        };

        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, new GitTaskWorktreeManager(), new DeterministicTaskVerificationRunner(), TimeProvider.System);
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var created = await CreateAndValidateManualDocTaskAsync(tasks, fixture.Root, projectStateId, project).ConfigureAwait(false);
        await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();

        var finalData = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var finalTask = finalData.Tasks.Single(t => t.Id == created.Id);
        var verificationStage = finalTask.WorkflowRevisions![^1].Stages.Single(s => s.Kind == TaskWorkflowStageKind.Verification);

        await Assert.That(attempt).IsEqualTo(2);
        await Assert.That(sawFailureDigest).IsTrue();
        await Assert.That(verificationStage.Attempts[^1].State).IsEqualTo(TaskWorkflowAttemptState.Passed);
    }

    [Test]
    public async Task CancelMidRunAbortsExecutionAndRemovesWorktreeAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var runtimeFixture = new RuntimeFixture();
        var enteredWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        runtimeFixture.RunHook = (req, _) =>
        {
            if (req.Prompt.Contains("Task Completeness Validation", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"isComplete\":true,\"summary\":\"Complete\",\"issues\":[]}"));
            }

            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "Doc plan",
                ["docs/guide.md",],
                [new TaskWorkflowSlicePlanPayload("Author guide", "Write docs/guide.md", ["c1",], ["docs/guide.md",]),]);
            var planJson = JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload);
            return Task.FromResult(CompletedResult(planJson));
        };
        runtimeFixture.WriteRunHook = async (_, ct) =>
        {
            enteredWrite.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            return CompletedResult("Unreachable");
        };

        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, new GitTaskWorktreeManager(), new DeterministicTaskVerificationRunner(), TimeProvider.System);
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var created = await CreateAndValidateManualDocTaskAsync(tasks, fixture.Root, projectStateId, project).ConfigureAwait(false);
        await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await enteredWrite.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

        await tasks.ControlAsync(project, created.Id, TaskControlAction.Cancel, CancellationToken.None).ConfigureAwait(false);

        var worktreePath = Path.Combine(fixture.Checkout, ".devagents", "worktrees", $"task-{created.Id}");
        await Assert.That(Directory.Exists(worktreePath)).IsFalse();

        var finalData = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var finalTask = finalData.Tasks.Single(t => t.Id == created.Id);
        await Assert.That(finalTask.LastControlAction).IsEqualTo(TaskControlAction.Cancel);
        await Assert.That(finalTask.IsArchived).IsTrue();
    }

    [Test]
    public async Task BaselineVerificationCacheReusesResultAcrossRequestsAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "devagents-verify-cache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var scriptPath = Path.Combine(tempDir, "verify.ps1");
            await File.WriteAllTextAsync(scriptPath, "Write-Output 'ok'; exit 0\n").ConfigureAwait(false);

            var runner = new DeterministicTaskVerificationRunner();
            var request = new TaskVerificationRequest(
                Guid.NewGuid(),
                tempDir,
                "abc1234567",
                "abc1234567",
                TaskWorkflowProfile.CodeTdd,
                null,
                "verify.ps1",
                "blob-1",
                RunScript: true,
                IsBaselineCheck: true);

            var first = await runner.VerifyAsync(request, CancellationToken.None).ConfigureAwait(false);
            File.Delete(scriptPath);
            var second = await runner.VerifyAsync(request, CancellationToken.None).ConfigureAwait(false);

            await Assert.That(first.Passed).IsTrue();
            await Assert.That(first.FromBaselineCache).IsFalse();
            await Assert.That(second.Passed).IsTrue();
            await Assert.That(second.FromBaselineCache).IsTrue();
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public async Task VerifiedTaskAdmissionRejectsTamperedSettledAttemptAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var def = CreateDefinition("Documentation", ["docs/guide.md",]);
        var settledAttempt = new TaskWorkflowAttempt(
            1, TaskWorkflowAttemptState.Passed, TaskWorkflowActor.Agent, now, now, "abc", "Done", []);
        var stage = new TaskWorkflowStage(1, "Planning", TaskWorkflowStageKind.Planning, [settledAttempt,]);
        var task = new PreparedTask(
            1, [def,], 1, WorkflowRevisions: [new TaskWorkflowRevision(1, 1, [stage,], [], TaskWorkflowProfile.Documentation),]);
        var project = new RepositoryIdentity(RepositoryPlatform.GitHub, new Uri("https://api.github.com"), 1);
        var current = new TaskProjectData(TaskProjectData.CURRENT_SCHEMA_VERSION, Guid.NewGuid(), project, 1, [task,], [], [], [], null, 1);

        var tamperedAttempt = settledAttempt with { Summary = "Tampered", };
        var tamperedStage = stage with { Attempts = [tamperedAttempt,], };
        var tamperedTask = task with
        {
            WorkflowRevisions = [new TaskWorkflowRevision(1, 1, [tamperedStage,], [], TaskWorkflowProfile.Documentation),],
        };
        var updated = current with { Tasks = [tamperedTask,], };

        var threw = false;
        try
        {
            VerifiedTaskAdmission.ValidateNonAdmission(current, updated);
        }
        catch (InvalidOperationException)
        {
            threw = true;
        }

        await Assert.That(threw).IsTrue();
    }

    private static async Task<PreparedTask> CreateAndValidateManualDocTaskAsync(
        TaskPreparationService tasks, string root, Guid projectStateId, RepositoryIdentity project)
    {
        var created = await tasks.CreateManualTaskAsync(
            root,
            projectStateId,
            project,
            new TaskCreateRequest(
                "Documentation",
                "Write guide",
                "Create user guide",
                "Repository documentation update.",
                ["docs/guide.md",],
                ["Keep concise",],
                [new TaskCriterion("c1", "docs/guide.md exists", "Markdown link check", TaskCriterionKind.Outcome),],
                "main",
                "Updated docs/guide.md"),
            CancellationToken.None).ConfigureAwait(false);
        await tasks.ValidateTaskAsync(root, projectStateId, project, created.Id, CancellationToken.None).ConfigureAwait(false);
        return created;
    }

    private static TaskDefinition CreateDefinition(string kind, IReadOnlyList<string> scope)
    {
        return new(
            1,
            kind,
            "Sample",
            "Objective",
            "",
            scope,
            [],
            [new TaskCriterion("c1", "Outcome", "Proof", TaskCriterionKind.Outcome),],
            "main",
            "abc",
            [],
            [],
            "Deliverable",
            IsManual: true);
    }

    private static AgentRunResult CompletedResult(string response)
    {
        return new(
            RuntimeKind.Codex,
            "model-a",
            "high",
            "session-1",
            "run-1",
            AgentRunStatus.Completed,
            false,
            response,
            [new AgentToolCall("passenger", "workspace", AgentRunStatus.Completed),],
            null);
    }

    private static async Task InitializeRealGitRepoAsync(string checkout)
    {
        Directory.CreateDirectory(checkout);
        await File.WriteAllTextAsync(Path.Combine(checkout, "README.md"), "# Test Repo\n").ConfigureAwait(false);
        await RunGitAsync(checkout, ["init", "-b", "main",]).ConfigureAwait(false);
        await RunGitAsync(checkout, ["add", "README.md",]).ConfigureAwait(false);
        await RunGitAsync(checkout, ["commit", "-m", "chore: initial commit",]).ConfigureAwait(false);
    }

    private static async Task RunGitAsync(string workingDirectory, IReadOnlyList<string> args)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        startInfo.Environment["GIT_AUTHOR_NAME"] = "DevAgents";
        startInfo.Environment["GIT_AUTHOR_EMAIL"] = "devagents@local";
        startInfo.Environment["GIT_COMMITTER_NAME"] = "DevAgents";
        startInfo.Environment["GIT_COMMITTER_EMAIL"] = "devagents@local";

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start git.");
        await process.WaitForExitAsync().ConfigureAwait(false);
        if (process.ExitCode == 0)
        {
            return;
        }

        var err = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
        throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {err}");
    }
}