// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowExecutionTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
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

internal sealed partial class TaskWorkflowExecutionTests
{
    private static readonly Lazy<Task<string>> _templateRepo = new(CreateTemplateRepoAsync);

    [After(Class)]
    public static void CleanupTemplateRepo()
    {
        if (!_templateRepo.IsValueCreated || !_templateRepo.Value.IsCompletedSuccessfully)
        {
            return;
        }

        DeleteDirectoryBestEffort(_templateRepo.Value.Result);
    }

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

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}"));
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
        await Assert.That(latestRev.Stages.Any(s => s.Kind == TaskWorkflowStageKind.Delivery)).IsFalse();
        await Assert.That(finalTask.Delivery).IsNotNull();
        await Assert.That(finalTask.IsDone).IsTrue();
        await Assert.That(finalTask.WorktreeBranch).IsEqualTo($"docs/task-{created.Id}-documentation");
        await Assert.That(File.Exists(Path.Combine(fixture.Checkout, "docs", "guide.md"))).IsFalse();
        var worktreeGuidePath = Path.Combine(
            fixture.Checkout,
            ".devagents",
            "worktrees",
            TaskBranchNamer.ToWorktreeFolderName($"docs/task-{created.Id}-documentation"),
            "docs",
            "guide.md");
        await Assert.That(File.Exists(worktreeGuidePath)).IsTrue();
    }

    [Test]
    [Arguments("resume")]
    [Arguments("mixed")]
    [Arguments("conflict")]
    [Arguments("edited")]
    [Arguments("background")]
    [Arguments("git-failure")]
    [Arguments("unwritable-patch")]
    [Arguments("storage-failure")]
    public async Task MidStagePausePreservesOriginalWorkAsync(string scenario)
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var runtimeFixture = new RuntimeFixture();
        var planCalls = 0;
        var enteredWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowWriteFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writeAttempt = 0;
        var origin = Path.Combine(fixture.Root, "origin.git");
        string? resumedHead = null;
        string? remoteRefs = null;
        string? resumedPrompt = null;
        string? resumedDraft = null;
        string? worktree = null;
        var draft = "# Draft WIP\n" + new string('x', 20000) + "\nlast line\n";

        runtimeFixture.RunHook = (req, _) =>
        {
            if (req.Prompt.Contains("Task Completeness Validation", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"isComplete\":true,\"summary\":\"Complete\",\"issues\":[]}"));
            }

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}"));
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
                worktree = request.WorkingDirectory;
                await File.WriteAllTextAsync(docPath, draft, ct).ConfigureAwait(false);
                enteredWrite.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
                }
                finally
                {
                    stopping.TrySetResult();
                    await allowWriteFinish.Task.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None).ConfigureAwait(false);
                }
            }

            resumedHead = await RunGitAsync(request.WorkingDirectory, ["rev-parse", "HEAD",]).ConfigureAwait(false);
            remoteRefs = await RunGitAsync(origin, ["for-each-ref",]).ConfigureAwait(false);
            resumedPrompt = request.Prompt;
            resumedDraft = await File.ReadAllTextAsync(docPath, ct).ConfigureAwait(false);
            if (writeAttempt == 2)
            {
                return CompletedResult("") with { Status = AgentRunStatus.Failed, Diagnostic = "Retry before checkpoint.", };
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
            fixture.Service, store, agents, worktrees, verifier, TimeProvider.System,
            deliveryPublisher: scenario == "resume" ? new FakeTaskDeliveryPublisher() : null);
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var created = await CreateAndValidateManualDocTaskAsync(
            tasks, fixture.Root, projectStateId, project, TaskDeliveryMode.PullRequest).ConfigureAwait(false);
        await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await enteredWrite.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        var tree = worktree!;
        var patch = Path.Combine(fixture.Checkout, ".devagents", "tasks", "runs", $"task-{created.Id}-wip.patch");
        Directory.CreateDirectory(Path.GetDirectoryName(patch)!);
        if (scenario == "unwritable-patch")
        {
            Directory.CreateDirectory(patch);
        }
        else if (scenario == "resume")
        {
            await RunGitAsync(tree, ["add", "docs/guide.md",]).ConfigureAwait(false);
            await File.WriteAllTextAsync(patch, "legacy-only-copy").ConfigureAwait(false);
        }

        if (scenario != "resume")
        {
            await PrepareMixedChangesAsync(tree).ConfigureAwait(false);
        }

        if (scenario == "conflict")
        {
            var blob = (await RunGitAsync(tree, ["rev-parse", "HEAD:README.md",]).ConfigureAwait(false)).Trim();
            await RunGitAsync(tree, ["update-index", "--index-info",],
                $"0 {blob}\tREADME.md\n100644 {blob} 1\tREADME.md\n100644 {blob} 2\tREADME.md\n").ConfigureAwait(false);
        }

        var gitFile = Path.Combine(tree, ".git");
        var pointer = await File.ReadAllTextAsync(gitFile).ConfigureAwait(false);
        var index = Path.Combine(pointer["gitdir: ".Length..].Trim(), "index");
        var originalIndex = await File.ReadAllBytesAsync(index).ConfigureAwait(false);
        if (scenario is "git-failure" or "edited")
        {
            File.SetAttributes(gitFile, FileAttributes.Normal);
            await File.WriteAllTextAsync(gitFile, "invalid gitfile").ConfigureAwait(false);
        }

        if (scenario == "background")
        {
            await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        }

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var pause = tasks.ControlInWorkspaceAsync(
            fixture.Root, projectStateId, project, created.Id, TaskControlAction.Pause, deadline.Token);
        await stopping.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        try
        {
            if (scenario == "storage-failure")
            {
                // The pause request is durable, but settlement cannot open the task store.
                Directory.CreateDirectory(Path.Combine(fixture.Checkout, ".devagents", "tasks", "state.json"));
            }

            await Assert.That(pause.IsCompleted).IsFalse();
            await Assert.That(coordinator.IsRunning(projectStateId, created.Id)).IsTrue();
        }
        finally
        {
            allowWriteFinish.TrySetResult();
        }

        if (scenario == "storage-failure")
        {
            await Assert.That(() => pause).Throws<InvalidOperationException>();
        }
        else
        {
            await pause.ConfigureAwait(false);
        }

        await coordinator.PauseAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.IsRunning(projectStateId, created.Id)).IsFalse();
        await Assert.That(writeAttempt).IsEqualTo(1);
        await Assert.That(File.Exists(Path.Combine(tree, "docs", "guide.md"))).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(tree, "docs", "guide.md")).ConfigureAwait(false)).IsEqualTo(draft);
        var pausedIndex = await File.ReadAllBytesAsync(index).ConfigureAwait(false);
        await Assert.That(pausedIndex.SequenceEqual(originalIndex)).IsTrue();

        if (scenario == "storage-failure")
        {
            await Assert.That(coordinator.LastError!).Contains("Check task storage");
            await Assert.That(coordinator.LastError!).Contains(tree);

            // A direct retry after storage recovers can still see a Running attempt.
            Directory.Delete(Path.Combine(fixture.Checkout, ".devagents", "tasks", "state.json"));
            File.SetAttributes(gitFile, FileAttributes.Normal);
            await File.WriteAllTextAsync(gitFile, "invalid gitfile").ConfigureAwait(false);
            await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
            await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(coordinator.LastError!).Contains("Git status failed");
            await Assert.That(writeAttempt).IsEqualTo(1);
            await Assert.That((await File.ReadAllBytesAsync(index).ConfigureAwait(false)).SequenceEqual(originalIndex)).IsTrue();
            await File.WriteAllTextAsync(gitFile, pointer).ConfigureAwait(false);
            await AssertMixedChangesAsync(tree).ConfigureAwait(false);
            return;
        }

        var pausedData = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var pausedTask = pausedData.Tasks.Single(t => t.Id == created.Id);
        var pausedSliceStage = pausedTask.WorkflowRevisions![^1].Slices[0].Stages[0];
        await Assert.That(pausedSliceStage.Attempts[^1].State).IsEqualTo(TaskWorkflowAttemptState.Interrupted);
        var status = pausedSliceStage.Attempts[^1].Summary!;
        await Assert.That(status).Contains(tree);
        if (scenario != "resume")
        {
            if (scenario == "edited")
            {
                await tasks.EditDefinitionAsync(fixture.Root, projectStateId, project, created.Id, created.Current.Revision,
                    new TaskDefinitionEdit(created.Current.Title, "Updated objective", "Updated documentation.",
                        ["docs/guide.md",], ["Keep concise",], created.Current.AcceptanceCriteria, "Updated deliverable"),
                    CancellationToken.None).ConfigureAwait(false);
                await tasks.ValidateTaskAsync(fixture.Root, projectStateId, project, created.Id, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            if (scenario is "git-failure" or "edited" or "conflict")
            {
                var warning = scenario == "conflict" ? "Resolve unmerged entries" : "Git status failed";
                await Assert.That(status).Contains(warning);
                await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
                await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
                await Assert.That(coordinator.LastError!).Contains(warning);
                await Assert.That(writeAttempt).IsEqualTo(1);
                await Assert.That((await File.ReadAllBytesAsync(index).ConfigureAwait(false)).SequenceEqual(originalIndex)).IsTrue();
                if (scenario == "conflict")
                {
                    return;
                }

                await File.WriteAllTextAsync(gitFile, pointer).ConfigureAwait(false);
            }

            await Assert.That(File.Exists(patch)).IsFalse();
            await AssertMixedChangesAsync(tree).ConfigureAwait(false);
            return;
        }

        await Assert.That(await File.ReadAllTextAsync(patch).ConfigureAwait(false)).IsEqualTo("legacy-only-copy");

        // The first draft push failed offline. A retry must not publish the staged draft before the writer resumes.
        var pausedHead = await RunGitAsync(tree, ["rev-parse", "HEAD",]).ConfigureAwait(false);
        await RunGitAsync(fixture.Root, ["init", "--bare", origin,]).ConfigureAwait(false);
        await RunGitAsync(tree, ["remote", "add", "origin", origin,]).ConfigureAwait(false);
        await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();

        await Assert.That(writeAttempt).IsEqualTo(2);
        await Assert.That(resumedHead).IsEqualTo(pausedHead);
        await Assert.That(remoteRefs).IsEqualTo("");
        await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(writeAttempt).IsEqualTo(3);
        await Assert.That(resumedHead).IsEqualTo(pausedHead);
        await Assert.That(remoteRefs).IsEqualTo("");
        await Assert.That(resumedDraft).IsEqualTo(draft);
        await Assert.That(resumedPrompt!).Contains("Resumed Interrupted Work Summary");
        await Assert.That(resumedPrompt!).DoesNotContain("legacy-only-copy");
        await Assert.That(resumedPrompt!).DoesNotContain("last line");
        await Assert.That(await File.ReadAllTextAsync(patch).ConfigureAwait(false)).IsEqualTo("legacy-only-copy");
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

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}"));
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

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}"));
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

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}"));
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

        var worktreePath = Path.Combine(
            fixture.Checkout,
            ".devagents",
            "worktrees",
            TaskBranchNamer.ToWorktreeFolderName($"docs/task-{created.Id}-documentation"));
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

    [Test]
    public async Task TaskBranchNamerAndTimingSummaryProduceExpectedValuesAsync()
    {
        var generated = TaskBranchNamer.Generate(5, TaskWorkflowProfile.Documentation, "Add Quick Start Guide!");
        await Assert.That(generated).IsEqualTo("docs/task-5-add-quick-start-guide");
        await Assert.That(TaskBranchNamer.ToWorktreeFolderName(generated)).IsEqualTo("docs-task-5-add-quick-start-guide");
        await Assert.That(TaskBranchNamer.SanitizeBranchName("  feat\\my branch..bad ")).IsNull();
        await Assert.That(TaskBranchNamer.SanitizeBranchName("feat/custom_branch-1")).IsEqualTo("feat/custom_branch-1");

        var t0 = DateTimeOffset.UtcNow;
        var attempt1 = new TaskWorkflowAttempt(
            1, TaskWorkflowAttemptState.Passed, TaskWorkflowActor.Agent, t0, t0.AddSeconds(12), "abc", "Planned", []);
        var attempt2 = new TaskWorkflowAttempt(
            1, TaskWorkflowAttemptState.Passed, TaskWorkflowActor.Harness, t0.AddSeconds(12), t0.AddSeconds(20), "abc", "Verified", []);
        var stage1 = new TaskWorkflowStage(1, "Planning", TaskWorkflowStageKind.Planning, [attempt1,]);
        var stage2 = new TaskWorkflowStage(2, "Verification", TaskWorkflowStageKind.Verification, [attempt2,]);
        var def = CreateDefinition("Documentation", ["docs/guide.md",]);
        var task = new PreparedTask(
            5,
            [def,],
            1,
            WorkflowRevisions: [new TaskWorkflowRevision(1, 1, [stage1, stage2,], [], TaskWorkflowProfile.Documentation),]);

        var total = TaskWorkflowTimingSummary.CalculateTotalSeconds(task, 1);
        await Assert.That(total).IsEqualTo(20);

        var markdown = TaskWorkflowTimingSummary.BuildDeliveryBody(task, task.WorkflowRevisions![0], " 1 file changed");
        await Assert.That(markdown.Contains("Workflow Timing & Stage Summary", StringComparison.Ordinal)).IsTrue();
        await Assert.That(markdown.Contains("00:00:20", StringComparison.Ordinal)).IsTrue();
        await Assert.That(markdown.Contains("1 file changed", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task DeliveryStageRecordsPullRequestAndTimingWithFakePublisherAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var bareOrigin = Path.Combine(fixture.Root, "origin.git");
        await RunGitAsync(fixture.Root, ["init", "--bare", bareOrigin,]).ConfigureAwait(false);
        await RunGitAsync(fixture.Checkout, ["remote", "add", "origin", bareOrigin,]).ConfigureAwait(false);
        await RunGitAsync(fixture.Checkout, ["push", "-u", "origin", "main",]).ConfigureAwait(false);

        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.RunHook = (req, _) =>
        {
            if (req.Prompt.Contains("Task Completeness", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"isComplete\":true,\"summary\":\"Complete\",\"issues\":[]}"));
            }

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}"));
            }

            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "Doc slice",
                ["docs/guide.md",],
                [new TaskWorkflowSlicePlanPayload("Author guide", "Write docs/guide.md", ["c1",], ["docs/guide.md",]),]);
            return Task.FromResult(CompletedResult(
                JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload)));
        };
        runtimeFixture.WriteRunHook = async (request, ct) =>
        {
            var docPath = Path.Combine(request.WorkingDirectory, "docs", "guide.md");
            Directory.CreateDirectory(Path.GetDirectoryName(docPath)!);
            await File.WriteAllTextAsync(docPath, "# Guide\n\nSee [README](../README.md).\n", ct).ConfigureAwait(false);
            return CompletedResult("Updated docs/guide.md.");
        };

        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        var publisher = new FakeTaskDeliveryPublisher();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service,
            store,
            agents,
            new GitTaskWorktreeManager(),
            new DeterministicTaskVerificationRunner(),
            TimeProvider.System,
            deliveryPublisher: publisher);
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
                [new TaskCriterion("c1", "docs/guide.md exists", "Markdown link check", TaskCriterionKind.Outcome),],
                "main",
                "Updated docs/guide.md",
                TaskDeliveryMode.PullRequest,
                WorktreeBranch: "docs/custom-guide-branch"),
            CancellationToken.None).ConfigureAwait(false);
        await tasks.ValidateTaskAsync(fixture.Root, projectStateId, project, created.Id, CancellationToken.None).ConfigureAwait(false);

        await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();

        await Assert.That(publisher.Requests.Count).IsEqualTo(1);
        await Assert.That(publisher.Requests[0].ExistingPullRequestNumber).IsNull();
        await Assert.That(publisher.ReadyRequests.Count).IsEqualTo(1);
        await Assert.That(publisher.ReadyRequests[0].PullRequestNumber).IsEqualTo(77);
        await Assert.That(publisher.ReadyRequests[0].Body.Contains("Workflow Timing & Stage Summary", StringComparison.Ordinal))
            .IsTrue();

        var readyData = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        var readyTask = readyData.Tasks.Single(t => t.Id == created.Id);
        await Assert.That(readyTask.Delivery?.BranchName).IsEqualTo("docs/custom-guide-branch");
        await Assert.That(readyTask.Delivery?.PullRequestNumber).IsEqualTo(77);
        await Assert.That(readyTask.Delivery?.IsDraft).IsFalse();
        await Assert.That(readyTask.Delivery?.DeliveryPhase).IsEqualTo("ReadyForReview");
        await Assert.That(readyTask.IsDone).IsFalse();

        publisher.IsMerged = true;
        await coordinator.ReconcileOpenPullRequestsAsync(projectStateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);

        var loaded = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var finalTask = loaded.Tasks.Single(t => t.Id == created.Id);
        await Assert.That(finalTask.IsDone).IsTrue();
    }

    [Test]
    public async Task CodeTddWorkflowRequiresBehavioralRedFailureBeforeGreenAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.RunHook = (req, _) =>
        {
            if (req.Prompt.Contains("Task Completeness", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"isComplete\":true,\"summary\":\"Complete\",\"issues\":[]}"));
            }

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}"));
            }

            var plan = new TaskWorkflowPlanPayload(
                "CodeTdd",
                "TDD slice",
                ["src/Calc.cs", "tests/CalcTests.cs",],
                [new TaskWorkflowSlicePlanPayload("Add feature", "Implement Calc", ["c1",], ["src/Calc.cs", "tests/CalcTests.cs",]),]);
            return Task.FromResult(CompletedResult(
                JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload)));
        };

        var writeStep = 0;
        runtimeFixture.WriteRunHook = async (request, ct) =>
        {
            writeStep++;
            if (writeStep <= 2)
            {
                var testPath = Path.Combine(request.WorkingDirectory, "tests", "CalcTests.cs");
                Directory.CreateDirectory(Path.GetDirectoryName(testPath)!);
                await File.WriteAllTextAsync(testPath, $"// red attempt {writeStep}\n", ct).ConfigureAwait(false);
                return CompletedResult($"Red attempt {writeStep}");
            }

            var srcPath = Path.Combine(request.WorkingDirectory, "src", "Calc.cs");
            Directory.CreateDirectory(Path.GetDirectoryName(srcPath)!);
            await File.WriteAllTextAsync(srcPath, "// green impl\n", ct).ConfigureAwait(false);
            return CompletedResult("Green implementation");
        };

        var verifier = new FakeTaskVerificationRunner();
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, new GitTaskWorktreeManager(), verifier, TimeProvider.System);
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var created = await tasks.CreateManualTaskAsync(
            fixture.Root,
            projectStateId,
            project,
            new TaskCreateRequest(
                "Development",
                "Implement Calc",
                "Add calculator",
                "Code change",
                ["src/Calc.cs", "tests/CalcTests.cs",],
                [],
                [new TaskCriterion("c1", "Calc works", "Tests pass", TaskCriterionKind.Outcome),],
                "main",
                "Working Calc"),
            CancellationToken.None).ConfigureAwait(false);
        await tasks.ValidateTaskAsync(fixture.Root, projectStateId, project, created.Id, CancellationToken.None).ConfigureAwait(false);

        await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();

        // First Red attempt must be rejected because compilation failed (CS1002), not behavioral test failure.
        var afterFirstRun = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var firstRed = afterFirstRun.Tasks.Single(t => t.Id == created.Id).WorkflowRevisions![^1].Slices[0].Stages
            .Single(s => s.Kind == TaskWorkflowStageKind.Test);
        await Assert.That(firstRed.Attempts.Count).IsEqualTo(1);
        await Assert.That(firstRed.Attempts[0].State).IsEqualTo(TaskWorkflowAttemptState.Failed);

        // Resume after fixing Red test: second attempt fails behaviorally -> Red passes, then Green + Verification + Review + Delivery pass.
        await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();

        var loaded = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var finalTask = loaded.Tasks.Single(t => t.Id == created.Id);
        var slice = finalTask.WorkflowRevisions![^1].Slices[0];
        var redStage = slice.Stages.Single(s => s.Kind == TaskWorkflowStageKind.Test);
        var greenStage = slice.Stages.Single(s => s.Kind == TaskWorkflowStageKind.Implementation);
        await Assert.That(redStage.Attempts.Count).IsEqualTo(2);
        await Assert.That(redStage.Attempts[0].State).IsEqualTo(TaskWorkflowAttemptState.Failed);
        await Assert.That(redStage.Attempts[1].State).IsEqualTo(TaskWorkflowAttemptState.Passed);
        await Assert.That(greenStage.Attempts[^1].State).IsEqualTo(TaskWorkflowAttemptState.Passed);
        await Assert.That(finalTask.IsDone).IsTrue();
    }

    [Test]
    public async Task InvestigationWorkflowRunsReadOnlyAndSkipsReviewAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var runtimeFixture = new RuntimeFixture();
        var sawInvestigator = false;
        runtimeFixture.RunHook = (req, _) =>
        {
            if (req.Prompt.Contains("Task Completeness", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"isComplete\":true,\"summary\":\"Complete\",\"issues\":[]}"));
            }

            if (req.Prompt.Contains("Investigation", StringComparison.OrdinalIgnoreCase)
                && !req.Prompt.Contains("Planning", StringComparison.OrdinalIgnoreCase)
                && !req.Prompt.Contains("slice", StringComparison.OrdinalIgnoreCase))
            {
                sawInvestigator = true;
                return Task.FromResult(CompletedResult("Verified `README.md` at line 1."));
            }

            var plan = new TaskWorkflowPlanPayload(
                "Investigation",
                "Read-only check",
                [],
                [new TaskWorkflowSlicePlanPayload("Inspect README", "Inspect README.md", ["c1",], []),]);
            return Task.FromResult(CompletedResult(
                JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload)));
        };

        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, new GitTaskWorktreeManager(), new DeterministicTaskVerificationRunner(), TimeProvider.System);
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var created = await tasks.CreateManualTaskAsync(
            fixture.Root,
            projectStateId,
            project,
            new TaskCreateRequest(
                "Investigation",
                "Inspect repo",
                "Audit README",
                "Read-only audit",
                ["README.md",],
                [],
                [new TaskCriterion("c1", "README audited", "Cited findings", TaskCriterionKind.Outcome),],
                "main",
                "Audit report"),
            CancellationToken.None).ConfigureAwait(false);
        await tasks.ValidateTaskAsync(fixture.Root, projectStateId, project, created.Id, CancellationToken.None).ConfigureAwait(false);

        await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();

        var loaded = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var finalTask = loaded.Tasks.Single(t => t.Id == created.Id);
        var rev = finalTask.WorkflowRevisions![^1];
        await Assert.That(sawInvestigator).IsTrue();
        await Assert.That(rev.Stages.Any(s => s.Kind == TaskWorkflowStageKind.Review)).IsFalse();
        await Assert.That(rev.Stages.Any(s => s.Kind == TaskWorkflowStageKind.Delivery)).IsFalse();
        await Assert.That(finalTask.Delivery?.DeliveryPhase).IsEqualTo("CompletedInvestigation");
        await Assert.That(finalTask.IsDone).IsTrue();
    }

    [Test]
    public async Task ReviewReplanVerdictOpensNextWorkflowRevisionWithPriorFindingsAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var runtimeFixture = new RuntimeFixture();
        var reviewCalls = 0;
        var planCalls = 0;
        var sawPriorFindingsInPlan = false;
        runtimeFixture.RunHook = (req, _) =>
        {
            if (req.Prompt.Contains("Task Completeness", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"isComplete\":true,\"summary\":\"Complete\",\"issues\":[]}"));
            }

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                reviewCalls++;
                if (reviewCalls == 1)
                {
                    return Task.FromResult(CompletedResult(
                        "{\"verdict\":\"Replan\",\"summary\":\"Split slices\",\"findings\":[{\"severity\":\"Blocking\",\"filePath\":\"docs/guide.md\",\"summary\":\"Separate guide\"}]}"));
                }

                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}"));
            }

            planCalls++;
            if (planCalls == 2 && req.Prompt.Contains("Separate guide", StringComparison.Ordinal))
            {
                sawPriorFindingsInPlan = true;
            }

            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                $"Doc plan {planCalls}",
                ["docs/guide.md",],
                [new TaskWorkflowSlicePlanPayload("Author guide", "Write docs/guide.md", ["c1",], ["docs/guide.md",]),]);
            return Task.FromResult(CompletedResult(
                JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload)));
        };
        runtimeFixture.WriteRunHook = async (request, ct) =>
        {
            var docPath = Path.Combine(request.WorkingDirectory, "docs", "guide.md");
            Directory.CreateDirectory(Path.GetDirectoryName(docPath)!);
            await File.WriteAllTextAsync(docPath, "# Guide\n\nSee [README](../README.md).\n", ct).ConfigureAwait(false);
            return CompletedResult("Updated docs/guide.md.");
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

        var loaded = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var finalTask = loaded.Tasks.Single(t => t.Id == created.Id);
        await Assert.That(planCalls).IsEqualTo(2);
        await Assert.That(reviewCalls).IsEqualTo(2);
        await Assert.That(sawPriorFindingsInPlan).IsTrue();
        await Assert.That(finalTask.WorkflowRevisions!.Count).IsEqualTo(2);
        await Assert.That(finalTask.IsDone).IsTrue();
    }

    [Test]
    public async Task StartFromDifferentOpenWorkspaceStartsWorkflowCoordinatorAndRecordsRunningValidationAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var store = new FileTaskRepository();
        var runtimeFixture = new RuntimeFixture();
        var sawRunningValidationWithoutLock = false;
        runtimeFixture.RunHook = (req, _) =>
        {
            if (req.Prompt.Contains("Task Completeness", StringComparison.OrdinalIgnoreCase))
            {
                var midData = store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None)
                    .GetAwaiter().GetResult();
                var midTask = midData.Tasks.Single();
                var midStages = midTask.WorkflowRevisions is { Count: > 0, } revs ? revs[^1].Stages : [];
                var midValidation = midStages.FirstOrDefault(s => s.Kind == TaskWorkflowStageKind.Validation);
                var midAttempt = midValidation is { Attempts.Count: > 0, } ? midValidation.Attempts[^1] : null;
                sawRunningValidationWithoutLock = midAttempt?.State == TaskWorkflowAttemptState.Running;
                return Task.FromResult(CompletedResult("{\"isComplete\":true,\"summary\":\"Complete\",\"issues\":[]}"));
            }

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}"));
            }

            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "Doc plan",
                ["docs/guide.md",],
                [new TaskWorkflowSlicePlanPayload("Author guide", "Write docs/guide.md", ["c1",], ["docs/guide.md",]),]);
            return Task.FromResult(CompletedResult(
                JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload)));
        };
        runtimeFixture.WriteRunHook = async (request, ct) =>
        {
            var docPath = Path.Combine(request.WorkingDirectory, "docs", "guide.md");
            Directory.CreateDirectory(Path.GetDirectoryName(docPath)!);
            await File.WriteAllTextAsync(docPath, "# Guide\n\nSee [README](../README.md).\n", ct).ConfigureAwait(false);
            return CompletedResult("Updated docs/guide.md.");
        };

        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, new GitTaskWorktreeManager(), new DeterministicTaskVerificationRunner(), TimeProvider.System);
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var created = await tasks.CreateManualTaskAsync(
            fixture.Root,
            projectStateId,
            project,
            new TaskCreateRequest(
                "Write guide",
                "Documentation",
                "Create user guide",
                "Repository documentation update.",
                ["docs/guide.md",],
                ["Keep concise",],
                [new TaskCriterion("c1", "docs/guide.md exists", "Markdown link check", TaskCriterionKind.Outcome),],
                "main",
                "Updated docs/guide.md"),
            CancellationToken.None).ConfigureAwait(false);

        // Close active workspace so ControlInWorkspaceAsync exercises the cross-workspace / aggregate path.
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);

        await tasks.ControlInWorkspaceAsync(
            fixture.Root, projectStateId, project, created.Id, TaskControlAction.Start, CancellationToken.None)
            .ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();
        await Assert.That(sawRunningValidationWithoutLock).IsTrue();

        var loaded = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var finalTask = loaded.Tasks.Single(t => t.Id == created.Id);
        await Assert.That(finalTask.IsDone).IsTrue();
    }

    [Test]
    public async Task DefaultTaskDetailTabRoutesByTaskStatusAsync()
    {
        var baseDef = CreateDefinition("Documentation", ["docs/guide.md",]);
        var baseTask = new PreparedTask(1, [baseDef,], null);
        var now = DateTimeOffset.UtcNow;

        await Assert.That(DevAgents.Desktop.Services.TaskStatusPresentation.DefaultDetailTab(
            new(baseTask, PreparedTaskStatus.Backlog, null))).IsEqualTo(0);
        await Assert.That(DevAgents.Desktop.Services.TaskStatusPresentation.DefaultDetailTab(
            new(baseTask, PreparedTaskStatus.NeedsConfirmation, "Missing scope"))).IsEqualTo(0);
        var blockedTask = baseTask with
        {
            Revisions = [baseDef with { Prerequisites = [new(2, null, "Req", "main"),], },],
        };
        await Assert.That(DevAgents.Desktop.Services.TaskStatusPresentation.DefaultDetailTab(
            new(blockedTask, PreparedTaskStatus.Blocked, "Blocked"))).IsEqualTo(0);

        var runningOverview = new TaskOverview(baseTask with { QueueOrder = 1, }, PreparedTaskStatus.Ready, null, IsRunning: true);
        await Assert.That(DevAgents.Desktop.Services.TaskStatusPresentation.Resolve(runningOverview))
            .IsEqualTo(DevAgents.Desktop.Models.TaskDisplayStatus.Running);
        await Assert.That(DevAgents.Desktop.Services.TaskStatusPresentation.DefaultDetailTab(runningOverview)).IsEqualTo(4);

        await Assert.That(DevAgents.Desktop.Services.TaskStatusPresentation.DefaultDetailTab(
            new(baseTask with { QueueOrder = 1, }, PreparedTaskStatus.Ready, null))).IsEqualTo(4);
        await Assert.That(DevAgents.Desktop.Services.TaskStatusPresentation.DefaultDetailTab(
            new(baseTask with { QueueOrder = 1, }, PreparedTaskStatus.Paused, null))).IsEqualTo(4);

        var deliveryStage = new TaskWorkflowStage(
            1,
            "Delivery",
            TaskWorkflowStageKind.Delivery,
            [new TaskWorkflowAttempt(1, TaskWorkflowAttemptState.Passed, TaskWorkflowActor.Harness, now, now, "abc", "Done", []),]);
        var doneTask = baseTask with
        {
            QueueOrder = 1,
            WorkflowRevisions = [new TaskWorkflowRevision(1, 1, [deliveryStage,], [], TaskWorkflowProfile.Documentation),],
        };
        await Assert.That(DevAgents.Desktop.Services.TaskStatusPresentation.DefaultDetailTab(
            new(doneTask, PreparedTaskStatus.Done, null))).IsEqualTo(4);
        await Assert.That(DevAgents.Desktop.Services.TaskStatusPresentation.DefaultDetailTab(
            new(doneTask with { Delivery = new("docs/task-1", "/wt", TaskDeliveryMode.PullRequest), },
                PreparedTaskStatus.Done, null))).IsEqualTo(5);

        var cancelledWithoutWorkflow = baseTask with
        {
            ControlHistory = [new(TaskControlAction.Cancel, now, 1),],
        };
        await Assert.That(DevAgents.Desktop.Services.TaskStatusPresentation.DefaultDetailTab(
            new(cancelledWithoutWorkflow, PreparedTaskStatus.Cancelled, null))).IsEqualTo(0);
        await Assert.That(DevAgents.Desktop.Services.TaskStatusPresentation.DefaultDetailTab(
            new(cancelledWithoutWorkflow with { WorkflowRevisions = doneTask.WorkflowRevisions, },
                PreparedTaskStatus.Cancelled, null))).IsEqualTo(4);
    }

    [Test]
    public async Task TaskStatusPopupHeaderCountsDoNotUsePillBorderAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var card = new DevAgents.Desktop.Controls.StatusPopupCard()
            {
                Title = "All active tasks",
                CountText = "3",
                IsHeaderInteractive = true,
            };
            var window = new Avalonia.Controls.Window() { Content = card, Width = 320, Height = 160, };
            try
            {
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var interactiveCount = Avalonia.VisualTree.VisualExtensions
                    .GetVisualDescendants(card)
                    .OfType<Avalonia.Controls.TextBlock>()
                    .Single(text => text.Name == "InteractiveCount");
                await Assert.That(interactiveCount.IsVisible).IsTrue();
                await Assert.That(interactiveCount.Text).IsEqualTo("3");
                await Assert.That(interactiveCount.Parent is Avalonia.Controls.Border border
                    && border.Classes.Contains("usageStatusPill")).IsFalse();
                return true;
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task TaskWorkflowViewOmitsRequestsAndControlHistoryAndWrapsStageTitleAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var taskService = new TaskPreparationService(
            fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);

        var now = DateTimeOffset.UtcNow;
        var def = CreateDefinition("Documentation", ["docs/guide.md",]);
        var stage = new TaskWorkflowStage(
            1,
            "Task Completeness Validation",
            TaskWorkflowStageKind.Validation,
            [
                new TaskWorkflowAttempt(
                    1, TaskWorkflowAttemptState.Failed, TaskWorkflowActor.Agent, now, now, "manual-draft", "Failed", []),
            ]);
        var task = new PreparedTask(
            5,
            [def,],
            1,
            WorkflowRevisions:
            [
                new TaskWorkflowRevision(1, 1, [stage,], [], TaskWorkflowProfile.Documentation),
            ]);
        var overview = new TaskOverview(
            task, PreparedTaskStatus.Ready, null, CanQueue: true, CanPause: true, CanCancel: true);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var browser = new DevAgents.Desktop.ViewModels.WorkspaceBrowserViewModel(fixture.Service, tasks: taskService);
            var view = new DevAgents.Desktop.Views.TaskWorkflowView() { DataContext = browser, };
            var window = new Avalonia.Controls.Window() { Content = view, Width = 780, Height = 520, };
            try
            {
                window.Show();
                browser.OpenTaskDetail(overview);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var expanders = Avalonia.VisualTree.VisualExtensions
                    .GetVisualDescendants(view)
                    .OfType<Avalonia.Controls.Expander>()
                    .Select(exp => exp.Header?.ToString() ?? "")
                    .ToArray();
                await Assert.That(expanders.Contains(DevAgents.Desktop.Localization.Tasks.Requests)).IsFalse();
                await Assert.That(expanders.Contains(DevAgents.Desktop.Localization.Tasks.ControlHistory)).IsFalse();

                var card = Avalonia.VisualTree.VisualExtensions
                    .GetVisualDescendants(view)
                    .OfType<Avalonia.Controls.Button>()
                    .Single(btn => btn.Classes.Contains("workflowCard"));
                var titleText = Avalonia.VisualTree.VisualExtensions
                    .GetVisualDescendants(card)
                    .OfType<Avalonia.Controls.TextBlock>()
                    .First(tb => tb.FontWeight == Avalonia.Media.FontWeight.SemiBold);
                await Assert.That(titleText.TextWrapping).IsEqualTo(Avalonia.Media.TextWrapping.Wrap);
                await Assert.That(titleText.TextTrimming).IsEqualTo(Avalonia.Media.TextTrimming.CharacterEllipsis);
                await Assert.That(titleText.MaxLines).IsEqualTo(2);
                return true;
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task FailedValidationDoesNotAppendDuplicateExecutionErrorStageAndAllowsManualRetryAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.RunHook = (req, _) =>
        {
            if (req.Prompt.Contains("Task Completeness", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The saved model is unavailable.");
            }

            return Task.FromResult(CompletedResult("{}"));
        };

        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, new GitTaskWorktreeManager(), new DeterministicTaskVerificationRunner(), TimeProvider.System);
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var created = await tasks.CreateManualTaskAsync(
            fixture.Root,
            projectStateId,
            project,
            new TaskCreateRequest(
                "Write guide",
                "Documentation",
                "Create user guide",
                "Repository documentation update.",
                ["docs/guide.md",],
                ["Keep concise",],
                [new TaskCriterion("c1", "docs/guide.md exists", "Markdown link check", TaskCriterionKind.Outcome),],
                "main",
                "Updated docs/guide.md"),
            CancellationToken.None).ConfigureAwait(false);

        await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);

        var view = await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        var overview = view.Tasks.Single(t => t.Task.Id == created.Id);
        var rev = overview.Task.WorkflowRevisions![^1];
        await Assert.That(rev.Stages.Count).IsEqualTo(1);
        await Assert.That(rev.Stages[0].Kind).IsEqualTo(TaskWorkflowStageKind.Validation);
        await Assert.That(rev.Stages[0].Attempts[^1].State).IsEqualTo(TaskWorkflowAttemptState.Failed);
        await Assert.That(overview.CanQueue).IsTrue();
        await Assert.That(DevAgents.Desktop.Services.TaskStatusPresentation.Resolve(overview))
            .IsEqualTo(DevAgents.Desktop.Models.TaskDisplayStatus.Failed);
    }

    [Test]
    public async Task AggregateRunningStatusAndTaskBreadcrumbsWorkEndToEndAsync()
    {
        var def = CreateDefinition("Documentation", ["docs/guide.md",]);
        var now = DateTimeOffset.UtcNow;
        var runningTask = new PreparedTask(
            5,
            [def,],
            1,
            ControlHistory: [new(TaskControlAction.Start, now, 1),]);
        var selection = new DevAgents.Desktop.Models.TaskSelectionKey(
            "C:\\repo",
            Guid.NewGuid(),
            new RepositoryIdentity(RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), 1),
            5);
        var agg = new DevAgents.Desktop.Models.AggregateTaskItem(
            "repo",
            "repo",
            "owner/repo",
            runningTask,
            selection,
            new CommunityToolkit.Mvvm.Input.RelayCommand(() => { }),
            IsRunning: true);

        await Assert.That(DevAgents.Desktop.Services.TaskStatusPresentation.Resolve(agg))
            .IsEqualTo(DevAgents.Desktop.Models.TaskDisplayStatus.Running);
        await Assert.That(DevAgents.Desktop.Services.TaskStatusPresentation.PrimaryAction(agg))
            .IsEqualTo(TaskControlAction.Pause);

        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var store = new FileTaskRepository();
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var taskService = new TaskPreparationService(
            fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
        var created = await taskService.CreateManualTaskAsync(
            fixture.Root,
            projectStateId,
            project,
            new TaskCreateRequest(
                "Sample manual task",
                "Documentation",
                "Objective",
                "Context",
                ["docs/guide.md",],
                [],
                [new TaskCriterion("c1", "Outcome", "Proof", TaskCriterionKind.Outcome),],
                "main",
                "Deliverable"),
            CancellationToken.None).ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var appearance = new AppearanceFixture().CreateService();
            var model = new DevAgents.Desktop.ViewModels.WorkspaceViewModel(
                new DesktopChatFixture(),
                runtime,
                fixture.Service,
                appearance,
                taskService);
            await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            var rootNode = model.Browser.NavigationRoots
                .OfType<DevAgents.Desktop.ViewModels.WorkspaceRootNode>()
                .Single();
            var entry = rootNode.Groups.SelectMany(g => g.AllProjects).Single();
            await model.Browser.NavigateBreadcrumbAsync(rootNode, entry, 1, taskId: created.Id).ConfigureAwait(true);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            await Assert.That(model.Browser.IsTaskDetailOpen).IsTrue();
            await Assert.That(model.Browser.SelectedTask?.Task.Id).IsEqualTo(created.Id);

            var crumbs = model.HeaderBreadcrumbs;
            var tasksCrumb = crumbs.First(c => c.Label == DevAgents.Desktop.Localization.Nav.Tasks);
            var taskCrumb = crumbs.First(c => c.Label == created.DisplayReference);
            var detailTabCrumb = crumbs[^1];

            await Assert.That(taskCrumb.Siblings is not null).IsTrue();
            var siblingTasks = await taskCrumb.Siblings!().ConfigureAwait(true);
            await Assert.That(siblingTasks.Count).IsGreaterThanOrEqualTo(1);

            await Assert.That(detailTabCrumb.Siblings is not null).IsTrue();
            var tabChoices = await detailTabCrumb.Siblings!().ConfigureAwait(true);
            var workflowChoice = tabChoices.Single(c => c.Label == DevAgents.Desktop.Localization.Tasks.Workflow);
            workflowChoice.Navigate!.Execute(null);
            await Assert.That(model.Browser.TaskDetailTab).IsEqualTo(4);

            tasksCrumb.Navigate!.Execute(null);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            await Assert.That(model.Browser.IsTaskDetailOpen).IsFalse();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task StartClickImmediatelyTransitionsTaskToQueuedBeforeBackendCompletesAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var def = CreateDefinition("Documentation", ["docs/guide.md",]);
        var backlogTask = new PreparedTask(5, [def,], null);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var enteredBackend = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayedTasks = new GatedStartTaskService(backlogTask, enteredBackend, gate);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var browser = new DevAgents.Desktop.ViewModels.WorkspaceBrowserViewModel(fixture.Service, tasks: delayedTasks);
            using var monitorCts = new CancellationTokenSource();
            var monitor = browser.MonitorAsync(monitorCts.Token);
            try
            {
                await browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                browser.SelectProjectCommand.Execute(fixture.Service.State.Projects.Single());
                for (var attempt = 0; attempt < 50; attempt++)
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    if (browser.ProjectTasks.Count == 1
                        && browser.ApplyPrimaryTaskActionCommand.CanExecute(browser.ProjectTasks[0]))
                    {
                        break;
                    }

                    await Task.Delay(50).ConfigureAwait(true);
                }

                var row = browser.ProjectTasks.Single();
                await Assert.That(browser.ApplyPrimaryTaskActionCommand.CanExecute(row)).IsTrue();
                browser.OpenTaskDetail(row);
                await Assert.That(browser.TaskDetailTab).IsEqualTo(0);

                var startTask = browser.ApplyPrimaryTaskActionCommand.ExecuteAsync(row);
                await enteredBackend.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                // While backend ControlInWorkspaceAsync is still running, UI must ALREADY show Queued and switch to Workflow tab.
                await Assert.That(DevAgents.Desktop.Services.TaskStatusPresentation.Resolve(browser.SelectedTask!))
                    .IsEqualTo(DevAgents.Desktop.Models.TaskDisplayStatus.Queued);
                await Assert.That(browser.TaskDetailTab).IsEqualTo(4);

                gate.TrySetResult();
                await startTask.ConfigureAwait(true);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                await Assert.That(DevAgents.Desktop.Services.TaskStatusPresentation.Resolve(browser.SelectedTask!))
                    .IsEqualTo(DevAgents.Desktop.Models.TaskDisplayStatus.Running);
                return true;
            }
            finally
            {
                await monitorCts.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
            }
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task RuntimeDispatchPolicyNormalizesLegacyEffortSuffixedModelIdAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var model = new RuntimeModel("gemini-4-neon", "Gemini 4 Neon", ["low", "medium", "high", "xhigh",], "high", true);
        var snapshot = new RuntimeSnapshot(
            RuntimeKind.Gemini,
            RuntimeConnection.Connected,
            "user@example.com",
            "Google AI",
            ObservationState.Current,
            now,
            [model,],
            new RuntimeUsage(ObservationState.Current, now, [], true, true),
            null);
        var legacyPref = new RuntimePreference(RuntimeKind.Gemini, "gemini-4-neon-low", null, Guid.NewGuid());

        var normalized = DevAgents.Application.Runtimes.RuntimeDispatchPolicy.NormalizePreference(snapshot, legacyPref);
        await Assert.That(normalized.ModelId).IsEqualTo("gemini-4-neon");
        await Assert.That(normalized.ReasoningEffort).IsEqualTo("low");

        var diagnostic = DevAgents.Application.Runtimes.RuntimeDispatchPolicy.Evaluate(snapshot, legacyPref, isInteractive: true);
        await Assert.That(diagnostic).IsNull();
    }

    private static async Task<PreparedTask> CreateAndValidateManualDocTaskAsync(
        TaskPreparationService tasks, string root, Guid projectStateId, RepositoryIdentity project,
        TaskDeliveryMode? deliveryMode = null)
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
                "Updated docs/guide.md", deliveryMode),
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
            [],
            null);
    }

    private static async Task InitializeRealGitRepoAsync(string checkout)
    {
        var template = await _templateRepo.Value.ConfigureAwait(false);
        CopyDirectoryRecursive(template, checkout);
    }

    private static async Task<string> CreateTemplateRepoAsync()
    {
        var template = Path.Combine(Path.GetTempPath(), "devagents-git-template-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(template);
        await File.WriteAllTextAsync(Path.Combine(template, "README.md"), "# Test Repo\n").ConfigureAwait(false);
        await RunGitAsync(template, ["init", "-b", "main",]).ConfigureAwait(false);
        await RunGitAsync(template, ["add", "README.md",]).ConfigureAwait(false);
        await RunGitAsync(template, ["commit", "-m", "chore: initial commit",]).ConfigureAwait(false);
        return template;
    }

    private static void CopyDirectoryRecursive(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destinationDir, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var directory in Directory.GetDirectories(sourceDir))
        {
            CopyDirectoryRecursive(directory, Path.Combine(destinationDir, Path.GetFileName(directory)));
        }
    }

    private static void DeleteDirectoryBestEffort(string path)
    {
        try
        {
            if (!Directory.Exists(path))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(path, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Ignore transient file locks during test class teardown.
        }
    }

    private static async Task<string> RunGitAsync(string workingDirectory, IReadOnlyList<string> args, string? input = null)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = input is not null,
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
        if (input is not null)
        {
            await process.StandardInput.WriteAsync(input).ConfigureAwait(false);
            process.StandardInput.Close();
        }

        var stdout = process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(false);
        if (process.ExitCode == 0)
        {
            return await stdout.ConfigureAwait(false);
        }

        var err = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
        throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {err}");
    }

    private sealed class FakeTaskDeliveryPublisher : ITaskDeliveryPublisher
    {
        public List<TaskDraftPullRequestRequest> Requests { get; } = [];

        public List<TaskPullRequestReadyRequest> ReadyRequests { get; } = [];

        public bool IsMerged { get; set; }

        public Task<TaskDraftPullRequestResult> EnsureDraftPullRequestAsync(
            TaskDraftPullRequestRequest request, string token, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new TaskDraftPullRequestResult(
                77,
                new Uri("https://github.com/TedToolkit/DevAgents/pull/77"),
                true,
                "open"));
        }

        public Task<TaskDraftPullRequestResult> MarkPullRequestReadyAsync(
            TaskPullRequestReadyRequest request, string token, CancellationToken cancellationToken)
        {
            ReadyRequests.Add(request);
            return Task.FromResult(new TaskDraftPullRequestResult(
                request.PullRequestNumber,
                new Uri($"https://github.com/TedToolkit/DevAgents/pull/{request.PullRequestNumber}"),
                false,
                "open"));
        }

        public Task<TaskPullRequestStatusResult> GetPullRequestStatusAsync(
            RepositoryIdentity project, int pullRequestNumber, string token, CancellationToken cancellationToken)
        {
            return Task.FromResult(new TaskPullRequestStatusResult(
                pullRequestNumber,
                new Uri($"https://github.com/TedToolkit/DevAgents/pull/{pullRequestNumber}"),
                false,
                IsMerged ? "merged" : "open",
                IsMerged,
                "head",
                TaskPullRequestChecksState.Passed,
                "Passed"));
        }

        public Task<TaskPullRequestMergeResult> MergePullRequestAsync(
            TaskPullRequestMergeRequest request, string token, CancellationToken cancellationToken)
        {
            return Task.FromResult(new TaskPullRequestMergeResult(true, "merge-sha", "Merged"));
        }

        public Task<bool> CloseUnmergedPullRequestAsync(
            RepositoryIdentity project, int pullRequestNumber, string? comment, string token,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(true);
        }

        public Task DeleteRemoteBranchAsync(
            RepositoryIdentity project, string branchName, string token, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<long>> AssignSourceIssuesToSelfAsync(
            RepositoryIdentity project, IReadOnlyList<long> issueNumbers, string token, CancellationToken cancellationToken)
        {
            return Task.FromResult(issueNumbers);
        }

        public Task UnassignSourceIssuesFromSelfAsync(
            RepositoryIdentity project, IReadOnlyList<long> issueNumbers, string token, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }

    private sealed class FakeTaskVerificationRunner : ITaskVerificationRunner
    {
        private int _redCalls;

        public Task<TaskVerificationOutcome> VerifyAsync(
            TaskVerificationRequest request, CancellationToken cancellationToken)
        {
            if (request.ExpectBehavioralFailure)
            {
                _redCalls++;
                return _redCalls == 1
                    ? Task.FromResult(new TaskVerificationOutcome(
                        false, "Compilation failed (not behavioral).", "verify-red-1", "error CS1002: ; expected"))
                    : Task.FromResult(new TaskVerificationOutcome(
                        true, "Behavioral test failed as expected.", "verify-red-2"));
            }

            return Task.FromResult(new TaskVerificationOutcome(true, "All checks passed.", "verify-pass"));
        }
    }

#pragma warning disable RCS1231 // Interface implementation requires matching parameter modifiers.
    private sealed class GatedStartTaskService(
        PreparedTask task,
        TaskCompletionSource enteredBackend,
        TaskCompletionSource gate) : DevAgents.Application.Contracts.Services.ITaskService
    {
        private bool _started;

        public Task<TaskProjectView> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken)
        {
            var currentTask = _started
                ? task with
                {
                    QueueOrder = 1,
                    ControlHistory = [new(TaskControlAction.Start, DateTimeOffset.UtcNow, 1),],
                }
                : task;
            var overview = new TaskOverview(
                currentTask,
                PreparedTaskStatus.Backlog,
                null,
                CanQueue: !_started,
                CanPause: _started,
                CanCancel: true,
                IsRunning: _started);
            return Task.FromResult(new TaskProjectView([overview,], [], [], []));
        }

        public Task<TaskPreparation> PrepareAsync(
            RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<TaskPreparation> PrepareInWorkspaceAsync(
            string root, Guid projectStateId, RepositoryIdentity project,
            IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<TaskDefinition> EditDefinitionAsync(
            string root, Guid projectStateId, RepositoryIdentity project, int id, int expectedRevision,
            TaskDefinitionEdit edit, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<PreparedTask> CreateManualTaskAsync(
            string root, Guid projectStateId, RepositoryIdentity project,
            TaskCreateRequest request, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<TaskValidationResult> ValidateTaskAsync(
            string root, Guid projectStateId, RepositoryIdentity project, int id, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<string> SuggestFieldFixAsync(
            string root, Guid projectStateId, RepositoryIdentity project, int id,
            string fieldArea, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task QueueAsync(RepositoryIdentity project, int id, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task ControlAsync(RepositoryIdentity project, int id, TaskControlAction action, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public async Task ControlInWorkspaceAsync(
            string root, Guid projectStateId, RepositoryIdentity project,
            int id, TaskControlAction action, CancellationToken cancellationToken)
        {
            enteredBackend.TrySetResult();
            await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            _started = true;
        }
    }

    [Test]
    public async Task StreamingProgressEmitsThrottledLiveProgressNotStateChangedAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var registration = fixture.Service.State.Projects.Single().Registration;
        var project = registration.Identity;
        var projectStateId = registration.ProjectStateId;
        var clock = new RuntimeTestClock(new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero));
        var runtimeFixture = new RuntimeFixture();
        using var runtimeService = runtimeFixture.CreateService(clock);
        var agents = runtimeFixture.CreateWorkflow(runtimeService);
        var store = new FileTaskRepository();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, new GitTaskWorktreeManager(), new DeterministicTaskVerificationRunner(), clock);
        var events = new List<TaskWorkflowChangedEventArgs>();
        coordinator.WorkflowChanged += (_, args) =>
        {
            lock (events)
            {
                events.Add(args);
            }
        };

        var sink = coordinator.CreateThrottledProgress(projectStateId, project, 1, "Planning");

        sink.Report(new AgentRunEvent("chunk-1", null));
        sink.Report(new AgentRunEvent("chunk-2-dropped-within-300ms", null));
        clock.Advance(TimeSpan.FromMilliseconds(350));
        sink.Report(new AgentRunEvent("chunk-3-after-throttle", null));

        await Assert.That(events.Count).IsEqualTo(2);
        await Assert.That(events.All(item => item.Kind == TaskWorkflowChangeKind.LiveProgress)).IsTrue();
        await Assert.That(events[0].ProgressMessage).IsEqualTo("chunk-1");
        await Assert.That(events[1].ProgressMessage).IsEqualTo("chunk-3-after-throttle");
    }

    [Test]
    public async Task OrphanedRunningAttemptIsReconciledToInterruptedOnReadAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var registration = fixture.Service.State.Projects.Single().Registration;
        var project = registration.Identity;
        var projectStateId = registration.ProjectStateId;
        var store = new FileTaskRepository();
        var runtimeFixture = new RuntimeFixture();
        using var runtimeService = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtimeService);
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, new GitTaskWorktreeManager(), new DeterministicTaskVerificationRunner(),
            new RuntimeTestClock(new DateTimeOffset(2026, 12, 26, 1, 0, 0, TimeSpan.Zero)));
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var created = await tasks.CreateManualTaskAsync(
            fixture.Root, projectStateId, project,
            new TaskCreateRequest(
                "Documentation",
                "Recover orphan",
                "Ensure Running settles to Interrupted",
                "Context",
                ["docs/guide.md",],
                [],
                [new TaskCriterion("c1", "Recovered cleanly", "Interrupted state", TaskCriterionKind.Outcome),],
                "main",
                "Deliver"),
            CancellationToken.None).ConfigureAwait(false);

        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var runningTask = claim.Data.Tasks.Single(item => item.Id == created.Id) with
            {
                WorkflowRevisions =
                [
                    new TaskWorkflowRevision(
                        1,
                        1,
                        [
                            new TaskWorkflowStage(
                                1,
                                "Planning",
                                TaskWorkflowStageKind.Planning,
                                [
                                    new TaskWorkflowAttempt(
                                        1,
                                        TaskWorkflowAttemptState.Running,
                                        TaskWorkflowActor.Agent,
                                        DateTimeOffset.UtcNow.AddMinutes(-5),
                                        null,
                                        "main",
                                        "Planning...",
                                        []),
                                ]),
                        ],
                        [],
                        TaskWorkflowProfile.Documentation),
                ],
            };
            await claim.CommitAsync(
                claim.Data with { Tasks = claim.Data.Tasks.Select(item => item.Id == created.Id ? runningTask : item).ToArray(), },
                CancellationToken.None).ConfigureAwait(false);
        }

        var view = await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        var recovered = view.Tasks.Single(item => item.Task.Id == created.Id).Task;
        var attempt = recovered.WorkflowRevisions!.Single().Stages.Single().Attempts.Single();
        await Assert.That(attempt.State).IsEqualTo(TaskWorkflowAttemptState.Interrupted);
        await Assert.That(attempt.FinishedAt).IsNotNull();
    }

    [Test]
    public async Task FailedValidationRecordsStageSpecificErrorAndRuntimeModelAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var runtimeFixture = new RuntimeFixture()
        {
            Result = new(RuntimeKind.Codex, "model-a", "low", "session-v", "turn-v",
                AgentRunStatus.Completed, false, "", [], null),
        };
        using var runtime = runtimeFixture.CreateService();
        await runtime.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var tasks = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);

        var created = await tasks.CreateManualTaskAsync(
            fixture.Root,
            projectStateId,
            project,
            new TaskCreateRequest(
                "Documentation",
                "Validate empty output",
                "Ensure validation failure is clear",
                "Context",
                ["docs/guide.md",],
                [],
                [new TaskCriterion("c1", "Guide exists", "Link check", TaskCriterionKind.Outcome),],
                "main",
                "Deliver"),
            CancellationToken.None).ConfigureAwait(false);

        await Assert.That(() => tasks.ValidateTaskAsync(
            fixture.Root, projectStateId, project, created.Id, CancellationToken.None))
            .Throws<InvalidDataException>();

        var view = await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        var attempt = view.Tasks.Single(item => item.Task.Id == created.Id)
            .Task.WorkflowRevisions!.Single().Stages.Single().Attempts.Single();
        await Assert.That(attempt.State).IsEqualTo(TaskWorkflowAttemptState.Failed);
        await Assert.That(attempt.Runtime).IsEqualTo(RuntimeKind.Codex);
        await Assert.That(attempt.ModelId).IsEqualTo("model-a");
        await Assert.That(attempt.Summary!).Contains("Task completeness validation");
        await Assert.That(attempt.Summary!).DoesNotContain("Planner");
    }

    [Test]
    public async Task StageDetailViewDisplaysClearSummaryHidesInternalPlaceholdersAndDeduplicatesEvidenceAsync()
    {
        var now = new DateTimeOffset(2026, 12, 26, 4, 14, 7, TimeSpan.Zero);
        var stage = new TaskWorkflowStage(
            1,
            "Task Completeness Validation",
            TaskWorkflowStageKind.Validation,
            [
                new TaskWorkflowAttempt(
                    1,
                    TaskWorkflowAttemptState.Failed,
                    TaskWorkflowActor.Agent,
                    now,
                    now.AddSeconds(19),
                    "manual-draft",
                    "Validation received an empty response.",
                    [
                        new(TaskWorkflowEvidenceKind.Assessed, "Validation received an empty response.",
                            "validation-r1", "manual-draft"),
                    ],
                    RuntimeKind.Gemini,
                    "gemini-4-neon"),
            ]);

        var item = new DevAgents.Desktop.ViewModels.TaskWorkflowStageItem(stage);
        await Assert.That(item.StageDescription).IsEqualTo(DevAgents.Desktop.Localization.Tasks.StageDescValidation);
        await Assert.That(item.OutcomeHeader).IsEqualTo(DevAgents.Desktop.Localization.Tasks.StageOutcomeFailure);
        await Assert.That(item.LatestSummaryText).IsEqualTo("Validation received an empty response.");
        await Assert.That(item.LatestExecutorText).IsEqualTo("Gemini · gemini-4-neon");
        await Assert.That(item.HasLatestRevision).IsFalse();
        await Assert.That(item.HasLatestEvidence).IsFalse();
        await Assert.That(item.HasMultipleAttempts).IsFalse();
    }

    [Test]
    public async Task PreparedTaskDeserializesWhenQueueOrderIsOmittedAsync()
    {
        const string json = """
            {
              "id": 5,
              "revisions": [
                {
                  "revision": 1,
                  "kind": "Documentation",
                  "title": "Quickstart",
                  "objective": "Write guide",
                  "context": "Local test",
                  "scope": ["docs/guide.md"],
                  "constraints": [],
                  "acceptanceCriteria": [
                    { "id": "c1", "outcome": "Exists", "proof": "Test", "kind": "Outcome" }
                  ],
                  "targetBranch": "development",
                  "planningRevision": "manual-draft",
                  "sources": [],
                  "prerequisites": [],
                  "deliverable": "docs/guide.md",
                  "isManual": true
                }
              ]
            }
            """;

        var deserialized = System.Text.Json.JsonSerializer.Deserialize(
            json,
            DevAgents.Infrastructure.Tasks.TaskProjectJsonContext.Default.PreparedTask);
        await Assert.That(deserialized).IsNotNull();
        await Assert.That(deserialized!.Id).IsEqualTo(5);
        await Assert.That(deserialized.QueueOrder).IsNull();
    }

    [Test]
    public async Task WorkflowGuideDiagramCoversAllThreeProfilesAndButtonFlyoutAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            foreach (var profile in Enum.GetValues<TaskWorkflowProfile>())
            {
                var nodes = DevAgents.Desktop.Controls.TaskWorkflowDiagramEdges.NodesFor(profile);
                await Assert.That(nodes.Count).IsGreaterThanOrEqualTo(4);
                foreach (var node in nodes)
                {
                    _ = DevAgents.Desktop.Controls.TaskWorkflowDiagramEdges.PositionOf(profile, node);
                    foreach (var target in DevAgents.Desktop.Controls.TaskWorkflowDiagramEdges.OutgoingTargets(profile, node))
                    {
                        var route = DevAgents.Desktop.Controls.TaskWorkflowDiagramEdges.Route(profile, node, target);
                        await Assert.That(route.Count).IsGreaterThanOrEqualTo(2);
                    }
                }
            }

            var diagram = new DevAgents.Desktop.Views.TaskWorkflowDiagramView();
            diagram.SelectProfile(TaskWorkflowProfile.Documentation);
            await Assert.That(diagram.SelectedProfile).IsEqualTo(TaskWorkflowProfile.Documentation);
            diagram.InspectNode(DevAgents.Desktop.Models.WorkflowGuideNodeId.Review);
            await Assert.That(diagram.InspectedNode).IsEqualTo(DevAgents.Desktop.Models.WorkflowGuideNodeId.Review);

            var workflowView = new DevAgents.Desktop.Views.TaskWorkflowView();
            var guideButton = Avalonia.Controls.NameScopeExtensions.Find<Avalonia.Controls.Button>(
                workflowView, "WorkflowGuideButton");
            await Assert.That(guideButton).IsNotNull();
            await Assert.That(guideButton!.Flyout is DevAgents.Desktop.Controls.WorkspaceFlyout
            {
                Content: DevAgents.Desktop.Views.TaskWorkflowDiagramView,
            }).IsTrue();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task LiveStageDurationRefreshesInPlaceWithoutRebuildingGroupsAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runningAttempt = new TaskWorkflowAttempt(
                1,
                TaskWorkflowAttemptState.Running,
                TaskWorkflowActor.Agent,
                DateTimeOffset.UtcNow.AddSeconds(-5),
                null,
                "manual-draft",
                "Running",
                []);
            var stage = new TaskWorkflowStage(
                1,
                "Planning",
                TaskWorkflowStageKind.Planning,
                [runningAttempt,]);
            var group = new DevAgents.Desktop.ViewModels.TaskWorkflowGroup(
                0,
                "Planning",
                "Desc",
                [new DevAgents.Desktop.ViewModels.TaskWorkflowStageItem(stage),]);

            var stageRef = group.Stages[0];
            var initialText = stageRef.DurationText;
            await Task.Delay(1100).ConfigureAwait(true);
            group.RefreshLiveDuration();

            await Assert.That(ReferenceEquals(group.Stages[0], stageRef)).IsTrue();
            await Assert.That(stageRef.DurationText).IsNotEqualTo(initialText);
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task SelectingGroupClosesOpenTaskDetailAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var browser = new DevAgents.Desktop.ViewModels.WorkspaceBrowserViewModel(fixture.Service);
            await browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            var def = CreateDefinition("Documentation", ["docs/guide.md",]);
            var task = new PreparedTask(9, [def,], null);
            browser.OpenTaskDetail(new TaskOverview(task, PreparedTaskStatus.Backlog, null, true, false, false, false, false));
            await Assert.That(browser.IsTaskDetailOpen).IsTrue();

            var group = browser.Groups[0];
            browser.SelectGroupCommand.Execute(group);
            await Assert.That(browser.IsTaskDetailOpen).IsFalse();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task EvidenceItemFiltersRawGuidReferencesAndDiagramRoutesHaveNoCollinearOverlapAsync()
    {
        const string guid = "01406d8a-bb56-4536-907b-8b67ae4d0e1e";
        var filtered = DevAgents.Desktop.ViewModels.TaskWorkflowEvidenceItem.FormatMeaningfulReference(guid);
        await Assert.That(filtered).IsEqualTo("");

        foreach (var profile in Enum.GetValues<TaskWorkflowProfile>())
        {
            var nodes = DevAgents.Desktop.Controls.TaskWorkflowDiagramEdges.NodesFor(profile);
            var nodeRects = nodes.Select(node =>
            {
                var pos = DevAgents.Desktop.Controls.TaskWorkflowDiagramEdges.PositionOf(profile, node);
                return (Node: node, Left: pos.X, Top: pos.Y,
                    Right: pos.X + DevAgents.Desktop.Controls.TaskWorkflowDiagramEdges.NODE_WIDTH,
                    Bottom: pos.Y + DevAgents.Desktop.Controls.TaskWorkflowDiagramEdges.NODE_HEIGHT);
            }).ToArray();

            var segments = new List<(string Edge, Avalonia.Point A, Avalonia.Point B)>();
            foreach (var (from, to) in DevAgents.Desktop.Controls.TaskWorkflowDiagramEdges.AllTransitions(profile))
            {
                var route = DevAgents.Desktop.Controls.TaskWorkflowDiagramEdges.Route(profile, from, to);
                for (var i = 0; i < route.Count - 1; i++)
                {
                    var a = route[i];
                    var b = route[i + 1];
                    segments.Add(($"{from}->{to}", a, b));

                    foreach (var rect in nodeRects)
                    {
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
    }
#pragma warning restore RCS1231
}