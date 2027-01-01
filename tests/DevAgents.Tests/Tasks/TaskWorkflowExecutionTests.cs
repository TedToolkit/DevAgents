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
    public async Task TestFailureRetainsTheSourceFrameForTheWriterAsync()
    {
        const string frame = "at WorkspaceService.RefreshSlot.Dispose() in WorkspaceService.cs:line 858";
        var digest = FailureDigestExtractor.Extract(
            $"ObjectDisposedException: disposed\n   at System.Threading.Cancel()\n   {frame}", null);
        await Assert.That(digest).Contains(frame);
        await Assert.That(digest).DoesNotContain("System.Threading.Cancel");
        var fallback = FailureDigestExtractor.Extract($"Expected: 1\nActual: 2\n{frame}", null);
        await Assert.That(fallback).Contains("Expected: 1");
        await Assert.That(fallback).Contains("Actual: 2");
    }

    [Test]
    public async Task BuildFailurePreservesAnalyzerLocationsAndDeduplicatesTheSummaryAsync()
    {
        const string guard = "Selection.cs(152,9): error RCS1208: Reduce 'if' nesting";
        const string parameter = "Selection.cs(158,48): error RCS1231: Make parameter ref read-only";
        var digest = FailureDigestExtractor.Extract($"{guard}\n{parameter}\nBuild FAILED.\n{guard}\n{parameter}", null);
        await Assert.That(digest.Split(Environment.NewLine)).IsEquivalentTo(new[] { guard, parameter, "Build FAILED.", });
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
    [Arguments(false)]
    [Arguments(true)]
    public async Task DocumentationWorkflowExecutesInIsolatedWorktreeAndValidatesBeforePlanningAsync(bool repair)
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

        var definition = created.Current;
        var question = new TaskConfirmationItem("Who is the guide for?", "Maintainers", "Objective", Alternative: "Users");
        var edit = new TaskDefinitionEdit(definition.Title, definition.Objective, definition.Context, definition.Scope,
            definition.Constraints, definition.AcceptanceCriteria, definition.Deliverable, ConfirmationItems: [question,],
            UpdateConfirmationItems: true);
        await tasks.EditDefinitionAsync(fixture.Root, projectStateId, project, created.Id, definition.Revision, edit,
            CancellationToken.None).ConfigureAwait(false);
        var pending = (await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single().Task;
        await tasks.EditDefinitionAsync(fixture.Root, projectStateId, project, created.Id, pending.Current.Revision,
            edit with { ConfirmationAnswers = ["Users",], }, CancellationToken.None).ConfigureAwait(false);
        var validationCalls = 0;
        var planningPrompts = new List<string>();
        var reviewCalls = 0;
        runtimeFixture.RunHook = (req, _) =>
        {
            if (req.Prompt.Contains("Task Completeness Validation agent", StringComparison.OrdinalIgnoreCase))
            {
                validationCalls++;
                if (repair && validationCalls == 1)
                {
                    return Task.FromResult(CompletedResult("Validation follows."));
                }

                return Task.FromResult(CompletedResult("{\"isComplete\":true,\"summary\":\"Complete\",\"issues\":[]}"));
            }

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                reviewCalls++;
                if (repair && reviewCalls == 1)
                {
                    return Task.FromResult(CompletedResult("Checking..."));
                }

                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}"));
            }

            planningPrompts.Add(req.Prompt);
            if (repair && planningPrompts.Count <= 4)
            {
                return Task.FromResult(CompletedResult("I have a question before I can plan."));
            }

            if (repair && planningPrompts.Count == 5)
            {
                return Task.FromResult(CompletedResult("Here is the plan."));
            }

            if (repair && planningPrompts.Count == 6)
            {
                return Task.FromResult(CompletedResult("""{"profile":"Invalid","slices":[]}"""));
            }

            if (repair && planningPrompts.Count == 7)
            {
                return Task.FromResult(CompletedResult("""{"ownerQuestion":"Which edition should the guide cover?"}"""));
            }

            if (repair && planningPrompts.Count == 8)
            {
                return Task.FromResult(CompletedResult("""{"ownerQuestion":"Include public examples?"}"""));
            }

            planCalls++;
            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "Single doc slice",
                ["docs/guide.md",],
                [new TaskWorkflowSlicePlanPayload("Author guide", "Write docs/guide.md", ["c1",], ["docs/guide.md",]),]);
            var planJson = JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload);
            return Task.FromResult(CompletedResult(repair ? $"Plan follows.\n```json\n{planJson}\n```\nDone." : planJson));
        };

        var validation = await tasks.ValidateTaskAsync(fixture.Root, projectStateId, project, created.Id, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(validation.IsComplete).IsTrue();
        var validated = (await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single().Task;
        await Assert.That(validated.Current.ConfirmationItems).IsNull();
        await Assert.That(validated.Current.Context).Contains("Owner answer: Users");
        await Assert.That(TaskWorkflowStateStore.HasPassedValidationForCurrentDefinition(validated)).IsTrue();

        await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();
        if (repair)
        {
            await Assert.That(writeCalls).IsEqualTo(0);
            await Assert.That(planningPrompts.Count).IsEqualTo(4);
            await Assert.That(planningPrompts[1]).Contains("Cannot parse JSON at $, line 0, byte 0");
            await Assert.That(planningPrompts[1]).Contains("ownerQuestion");
            var waiting = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
            var stage = waiting.Tasks.Single().WorkflowRevisions![^1].Stages.Single(item => item.Kind == TaskWorkflowStageKind.Planning);
            await Assert.That(stage.Attempts.Single().State).IsEqualTo(TaskWorkflowAttemptState.NeedsInput);
            await Assert.That(stage.Attempts.Single().Summary).Contains("Retry Planning");
            await Assert.That(stage.Attempts.Single().Evidence.Single().RequiresExplicitRetry).IsTrue();
            await Assert.That(() => tasks.RespondToNeedsInputAsync(fixture.Root, projectStateId, project, created.Id, "Do not retry",
                CancellationToken.None)).Throws<InvalidOperationException>();
            await Assert.That(planningPrompts.Count).IsEqualTo(4);
            await Assert.That(planningPrompts[3]).Contains("I have a question before I can plan.");
            await tasks.RespondToNeedsInputAsync(fixture.Root, projectStateId, project, created.Id, "Retry",
                CancellationToken.None).ConfigureAwait(false);
            await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(planningPrompts.Count).IsEqualTo(7);
            await Assert.That(planningPrompts[5]).Contains("Here is the plan.");
            await Assert.That(planningPrompts[6]).Contains("Set $.profile");
            await Assert.That(writeCalls).IsEqualTo(0);
            await tasks.RespondToNeedsInputAsync(fixture.Root, projectStateId, project, created.Id, "Community edition",
                CancellationToken.None).ConfigureAwait(false);
            await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(planningPrompts[^1]).Contains("Which edition should the guide cover?");
            await Assert.That(writeCalls).IsEqualTo(0);
            await tasks.RespondToNeedsInputAsync(fixture.Root, projectStateId, project, created.Id, "Yes",
                CancellationToken.None).ConfigureAwait(false);
            await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(planningPrompts[^1]).Contains("Which edition should the guide cover?\nOwner answer: Community edition");
            await Assert.That(planningPrompts[^1]).Contains("Include public examples?\nOwner answer: Yes");
        }

        var loaded = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var finalTask = loaded.Tasks.Single(t => t.Id == created.Id);
        var latestRev = finalTask.WorkflowRevisions![^1];
        var planningStage = latestRev.Stages.FirstOrDefault(s => s.Kind == TaskWorkflowStageKind.Planning);
        var lastAttempt = planningStage is { Attempts.Count: > 0, } ? planningStage.Attempts[^1] : null;
        await Assert.That(lastAttempt?.Summary ?? "").IsNotEqualTo("");
        await Assert.That(lastAttempt?.State).IsEqualTo(TaskWorkflowAttemptState.Passed);

        await Assert.That(validationCalls).IsEqualTo(repair ? 2 : 1);
        await Assert.That(reviewCalls).IsEqualTo(repair ? 2 : 1);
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
            TaskBranchNamer.ToWorktreeFolderName(created.Id, $"docs/task-{created.Id}-documentation"),
            "docs",
            "guide.md");
        await Assert.That(File.Exists(worktreeGuidePath)).IsTrue();
    }

    /// <summary>Validation cannot publish a late result into a new workflow for the same definition.</summary>
    [Test]
    [Arguments("replace")]
    [Arguments("cancel")]
    [Arguments("interrupt")]
    public async Task LateValidationCannotAdvanceAfterInterruptionAsync(string reason)
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var dispatched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<AgentRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var runtimeFixture = new RuntimeFixture()
        {
            RunHook = (_, _) =>
            {
                dispatched.TrySetResult();
                return answer.Task;
            },
        };
        using var runtime = runtimeFixture.CreateService();
        var repository = new FileTaskRepository();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var tasks = new TaskPreparationService(fixture.Service, repository, agents, TimeProvider.System);
        var task = await tasks.CreateManualTaskAsync(fixture.Root, projectId, project,
            new TaskCreateRequest("Documentation", "Validate guide", "Exercise validation", "Context", ["README.md",], [],
                [new TaskCriterion("c1", "Docs", "Check", TaskCriterionKind.Outcome),], "main", "Guide"), CancellationToken.None)
            .ConfigureAwait(false);
        using var cancellation = new CancellationTokenSource();
        var pending = tasks.ValidateTaskAsync(fixture.Root, projectId, project, task.Id, cancellation.Token);
        await dispatched.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        var restarted = new TaskWorkflowStateStore(new FileTaskRepository(), TimeProvider.System, agents, (_, _, _, _, _) => { });
        var before = await restarted.ReloadTaskAsync(projectId, project, fixture.Checkout, task.Id, CancellationToken.None)
            .ConfigureAwait(false);
        var started = before.WorkflowRevisions!.Single().Stages.Single().Attempts.Single();
        var replaceWorkflow = reason == "replace";
        if (replaceWorkflow)
        {
            await restarted.ReconcileOrphanedProjectRunsAsync(projectId, project, fixture.Checkout, _ => false, CancellationToken.None)
                .ConfigureAwait(false);
            _ = await restarted.OpenNextWorkflowRevisionAsync(projectId, project, fixture.Checkout, task.Id, task.Current.Revision,
                TaskWorkflowProfile.Documentation, CancellationToken.None).ConfigureAwait(false);
        }
        else if (reason == "cancel")
        {
            await tasks.ControlAsync(project, task.Id, TaskControlAction.Cancel, CancellationToken.None).ConfigureAwait(false);
        }
        else
        {
            await cancellation.CancelAsync().ConfigureAwait(false);
        }

        answer.SetResult(CompletedResult("""{"isComplete":true,"summary":"Complete","issues":[]}"""));
        if (reason != "interrupt")
        {
            await Assert.That(() => pending).Throws<WorkflowAttemptException>();
        }
        else
        {
            await Assert.That(() => pending).Throws<OperationCanceledException>();
        }

        var after = await restarted.ReloadTaskAsync(projectId, project, fixture.Checkout, task.Id, CancellationToken.None)
            .ConfigureAwait(false);
        var revisions = after.WorkflowRevisions!;
        await Assert.That(revisions.Count).IsEqualTo(replaceWorkflow ? 2 : 1);
        var validation = revisions[0].Stages.Single().Attempts.Single();
        await Assert.That(validation.AttemptId).IsNotNull();
        await Assert.That(validation.State).IsEqualTo(TaskWorkflowAttemptState.Interrupted);
        await Assert.That(validation.AttemptId).IsEqualTo(started.AttemptId);
        await Assert.That(revisions.Skip(1).SelectMany(rev => rev.Stages).SelectMany(stage => stage.Attempts)).IsEmpty();
    }

    /// <summary>Late planner results cannot settle the retry or start a writable slice after recovery.</summary>
    [Test]
    [Arguments("success")]
    [Arguments("failure")]
    [Arguments("malformed")]
    public async Task LatePlannerCannotSettleRestartedAttemptAsync(string outcome)
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var dispatched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<AgentRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0;
        var runtimeFixture = new RuntimeFixture()
        {
            RunHook = (_, _) => Task.FromResult(CompletedResult("""{"isComplete":true,"summary":"Complete","issues":[]}""")),
            WriteRunHook = (_, _) =>
            {
                Interlocked.Increment(ref writes);
                return Task.FromResult(CompletedResult("Unexpected write."));
            },
        };
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, new GitTaskWorktreeManager(), new DeterministicTaskVerificationRunner(), TimeProvider.System);
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);
        var task = await CreateAndValidateManualDocTaskAsync(tasks, fixture.Root, projectId, project).ConfigureAwait(false);
        runtimeFixture.RunHook = (_, ct) =>
        {
            dispatched.TrySetResult();
            return answer.Task.WaitAsync(ct);
        };

        await tasks.ControlAsync(project, task.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await dispatched.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        var restarted = new TaskWorkflowStateStore(new FileTaskRepository(), TimeProvider.System, agents, (_, _, _, _, _) => { });
        await restarted.ReconcileOrphanedProjectRunsAsync(projectId, project, fixture.Checkout, _ => false, CancellationToken.None)
            .ConfigureAwait(false);
        var recovered = await restarted.ReloadTaskAsync(projectId, project, fixture.Checkout, task.Id, CancellationToken.None)
            .ConfigureAwait(false);
        var workflow = recovered.WorkflowRevisions![^1];
        var planning = workflow.Stages.Single(s => s.Kind == TaskWorkflowStageKind.Planning);
        await Assert.That(planning.Attempts.Single().State).IsEqualTo(TaskWorkflowAttemptState.Interrupted);
        _ = await restarted.BeginAttemptAsync(projectId, project, fixture.Checkout, task.Id, workflow, planning,
            TaskWorkflowActor.Agent, "retry", "Retry planning.", null, CancellationToken.None).ConfigureAwait(false);
        var before = await new FileTaskRepository().ReadAsync(projectId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);

        var plan = new TaskWorkflowPlanPayload("Documentation", "Late plan", ["docs/guide.md",], []);
        answer.SetResult(outcome switch
        {
            "success" => CompletedResult(JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload)),
            "failure" => CompletedResult("") with { Status = AgentRunStatus.Failed, Diagnostic = "Late failure.", },
            _ => CompletedResult("{"),
        });
        await coordinator.WaitForIdleAsync(projectId, task.Id, CancellationToken.None).ConfigureAwait(false);

        var after = await new FileTaskRepository().ReadAsync(projectId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        var retry = after.Tasks.Single().WorkflowRevisions![^1].Stages.Single(s => s.Id == planning.Id).Attempts[^1];
        await Assert.That(retry.State).IsEqualTo(TaskWorkflowAttemptState.Running);
        await Assert.That(retry.FinishedAt).IsNull();
        await Assert.That(retry.Evidence).IsEmpty();
        await Assert.That(retry.Summary).IsEqualTo("Retry planning.");
        await Assert.That(after.Revision).IsEqualTo(before.Revision);
        await Assert.That(writes).IsEqualTo(0);
        await Assert.That(coordinator.LastError).IsNotNull();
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
        var attempts = finalTask.WorkflowRevisions![^1].Slices.Single().Stages.Single().Attempts;
        await Assert.That(attempts.Count).IsEqualTo(3);
        await Assert.That(attempts[1].Actor).IsEqualTo(TaskWorkflowActor.Harness);
        await Assert.That(attempts[1].State).IsEqualTo(TaskWorkflowAttemptState.Failed);
        await Assert.That(attempts[1].FinishedAt).IsEqualTo(attempts[1].StartedAt);
        await Assert.That(attempts.All(item => item.AttemptId.HasValue)).IsTrue();
        await Assert.That(attempts.Select(item => item.AttemptId).Distinct().Count()).IsEqualTo(3);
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
            TaskBranchNamer.ToWorktreeFolderName(created.Id, $"docs/task-{created.Id}-documentation"));
        await Assert.That(Directory.Exists(worktreePath)).IsFalse();

        var finalData = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var finalTask = finalData.Tasks.Single(t => t.Id == created.Id);
        var cancelled = finalTask.WorkflowRevisions![^1].Slices.Single().Stages.Single().Attempts.Single();
        await Assert.That(cancelled.State).IsEqualTo(TaskWorkflowAttemptState.Interrupted);
        await Assert.That(cancelled.FinishedAt).IsNotNull();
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
        await Assert.That(publisher.ReadyRequests[0].Identity).IsEqualTo(publisher.Requests[0].Identity with
        {
            Url = new("https://github.com/TedToolkit/DevAgents/pull/77"),
        });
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
    public async Task APreviousCheckCannotStandInForAnotherRefactorOnTheSameCommitAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var writer = new TaskWorkflowAttempt(1, TaskWorkflowAttemptState.Passed, TaskWorkflowActor.Agent, now, now,
            "unchanged", "No edits", [], AttemptId: Guid.NewGuid());
        var verification = writer with
        {
            Actor = TaskWorkflowActor.Harness,
            AttemptId = Guid.NewGuid(),
            Evidence = [new(TaskWorkflowEvidenceKind.Verified, "Passed", null, "unchanged", VerifiedAttemptId: writer.AttemptId),],
        };
        var stage = new TaskWorkflowStage(1, "Refactor", TaskWorkflowStageKind.Refactoring, [writer,]);
        var check = new TaskWorkflowStage(2, "Check", TaskWorkflowStageKind.Verification, [verification,]);
        await Assert.That(TaskWorkflowSliceExecutor.HasCurrentCheck(stage, check)).IsTrue();
        var repeat = stage with { Attempts = [writer, writer with { Number = 2, AttemptId = Guid.NewGuid(), },], };
        await Assert.That(TaskWorkflowSliceExecutor.HasCurrentCheck(repeat, check)).IsFalse();
        var missingScript = await new DeterministicTaskVerificationRunner().VerifyAsync(
            new TaskVerificationRequest(Guid.NewGuid(), Environment.CurrentDirectory, "a", "b", TaskWorkflowProfile.CodeTdd,
                [], null, null, RunScript: false, IsSliceCheck: true), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(missingScript.Passed).IsFalse();
    }

    [Test]
    public async Task ReviewFindingsSurviveInterruptedReworkUntilTheNextCheckpointAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var findings = new TaskWorkflowAttempt(1, TaskWorkflowAttemptState.Failed, TaskWorkflowActor.Harness, now, now,
            null, "Allow deselection", []);
        var failed = new TaskWorkflowAttempt(2, TaskWorkflowAttemptState.Failed, TaskWorkflowActor.Agent, now, now,
            null, "Thread already has an active writer", []);
        var stage = new TaskWorkflowStage(1, "Green", TaskWorkflowStageKind.Implementation, [findings, failed,]);
        await Assert.That(TaskWorkflowSliceExecutor.PendingRework(stage)).IsEqualTo("Allow deselection");
        var interrupted = failed with { Number = 3, State = TaskWorkflowAttemptState.Interrupted, };
        await Assert.That(TaskWorkflowSliceExecutor.PendingRework(stage with { Attempts = [findings, failed, interrupted,], }))
            .IsEqualTo("Allow deselection");
        var repaired = failed with { Number = 3, State = TaskWorkflowAttemptState.Passed, };
        await Assert.That(TaskWorkflowSliceExecutor.PendingRework(stage with { Attempts = [findings, failed, repaired,], }))
            .IsNull();
        await Assert.That(TaskWorkflowSliceExecutor.PendingRework(stage with { Attempts = [failed,], })).IsNull();
    }

    [Test]
    public async Task VerificationRetryOnlyHandsOffTheMatchingWriterFailureAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();
        var writer = new TaskWorkflowAttempt(1, TaskWorkflowAttemptState.Passed, TaskWorkflowActor.Agent, now, now,
            "sha", "Implementation ready", [], AttemptId: id);
        var failure = new TaskWorkflowAttempt(1, TaskWorkflowAttemptState.NeedsInput, TaskWorkflowActor.Harness, now, now,
            "sha", "Check failed", [new(TaskWorkflowEvidenceKind.Verified, "Earlier behavior", null, "sha",
                RequiresExplicitRetry: true, VerifiedAttemptId: id),]);
        var retry = new TaskWorkflowAttempt(2, TaskWorkflowAttemptState.ChangesRequested, TaskWorkflowActor.Human, now, now,
            "sha", "Retry", []);
        var implementation = new TaskWorkflowStage(1, "Green", TaskWorkflowStageKind.Implementation, [writer,]);
        var check = new TaskWorkflowStage(2, "Check", TaskWorkflowStageKind.Verification, [failure, retry,]);
        await Assert.That(TaskWorkflowSliceExecutor.RetryDiagnostic(implementation, check)).IsEqualTo("Earlier behavior");
        var blocked = failure with { Actor = TaskWorkflowActor.Agent, Number = 2, };
        var interrupted = implementation with { Attempts = [writer, blocked, retry with { Number = 3, },], };
        await Assert.That(TaskWorkflowSliceExecutor.RetryDiagnostic(interrupted, check)).IsEqualTo("Earlier behavior");
        var rework = failure with { State = TaskWorkflowAttemptState.Failed, Number = 2, };
        var reopened = implementation with { Attempts = [writer, rework,], };
        await Assert.That(TaskWorkflowSliceExecutor.RetryDiagnostic(reopened, check)).IsNull();
        await Assert.That(TaskWorkflowSliceExecutor.RetryDiagnostic(implementation, check with { Attempts = [failure,], })).IsNull();
        var repeated = implementation with { Attempts = [writer with { AttemptId = Guid.NewGuid(), },], };
        await Assert.That(TaskWorkflowSliceExecutor.RetryDiagnostic(repeated, check)).IsNull();
        var changed = implementation with { Attempts = [writer with { CandidateRevision = "next", },], };
        await Assert.That(TaskWorkflowSliceExecutor.RetryDiagnostic(changed, check)).IsNull();
    }

    [Test]
    [Arguments("renamed.md", "README.md")]
    [Arguments("renamed.md", "renamed.md")]
    [Arguments(".README.md", "README.md")]
    public async Task CheckpointRequiresBothPathsOfAStagedRenameAsync(string destination, string allowed)
    {
        using var fixture = new WorkspaceFixture();
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        await RunGitAsync(fixture.Checkout, ["mv", "README.md", destination,]).ConfigureAwait(false);
        var manager = new GitTaskWorktreeManager();
        var result = await manager.CommitCheckpointAsync(fixture.Checkout, "test: change path", [allowed,], false,
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.FrameViolation).Contains("outside the planned target files");
        await Assert.That(result.ChangedFiles).Contains("README.md");
        await Assert.That(result.ChangedFiles).Contains(destination);
    }

    [Test]
    public async Task RedRepairOnlyReceivesCompilerErrorsFromChangedTestFilesAsync()
    {
        var root = Path.Combine(Environment.CurrentDirectory, "repo");
        var relevant = Path.Combine(root, "tests", "CalcTests.cs") + "(100,23): error TUnitAssertions0015: Use .IsFalse()";
        const string unrelated = "vendor/tests/CalcTests.cs(1,2): error CS1002: ; expected";
        const string external = "../other/tests/CalcTests.cs(1,2): error CS1002: ; expected";
        string[] paths = ["tests/CalcTests.cs",];
        await Assert.That(DeterministicTaskVerificationRunner.ChangedFileBuildErrors(root, unrelated, relevant, paths)).IsEqualTo(relevant);
        await Assert.That(DeterministicTaskVerificationRunner.ChangedFileBuildErrors(root, unrelated, external, paths)).IsNull();
        var repeated = string.Join('\n', Enumerable.Range(1, 20).Select(line =>
            $"tests/CalcTests.cs({line},3): error CA2007: ConfigureAwait (https://example.com/{new string('x', 250)})"));
        var digest = DeterministicTaskVerificationRunner.ChangedFileBuildErrors(root, repeated + "\n" + relevant, "", paths);
        await Assert.That(digest).Contains("error CA2007");
        await Assert.That(digest).Contains("error TUnitAssertions0015");
    }

    [Test]
    public async Task ImplementationDiagnosticsPreserveDistinctAnalyzersAcrossFilesAsync()
    {
        var errors = string.Join('\n', Enumerable.Range(1, 30).Select(line =>
            $"src/Decision.cs({line},3): error RCS1016: Use block body (https://example.com/{new string('x', 250)})"));
        const string last = "src/Preview.cs(19,28): error CS1002: ; expected";
        var digest = DeterministicTaskVerificationRunner.BuildDiagnostics(errors + "\n" + last, errors);
        await Assert.That(digest).Contains("Decision.cs(1,3): error RCS1016");
        await Assert.That(digest).Contains("Preview.cs(19,28): error CS1002");
        await Assert.That(digest!.Length).IsLessThanOrEqualTo(4000);
        await Assert.That(DeterministicTaskVerificationRunner.BuildDiagnostics("Test failed", "")).IsNull();
    }

    [Test]
    public async Task RedRepairCannotReplaceTheOriginalTestFilesAsync()
    {
        using var fixture = new WorkspaceFixture();
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var folder = Directory.CreateDirectory(Path.Combine(fixture.Checkout, "tests"));
        await File.WriteAllTextAsync(Path.Combine(folder.FullName, "OtherTests.cs"), "// replacement").ConfigureAwait(false);
        var request = new TaskVerificationRequest(Guid.NewGuid(), fixture.Checkout, "a", "a", TaskWorkflowProfile.CodeTdd,
            [], "README.md", null, RunScript: true, ExpectBehavioralFailure: true, RedRepairPaths: ["tests/CalcTests.cs",]);
        var result = await new DeterministicTaskVerificationRunner().VerifyAsync(request, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(result.ArtifactReference).IsEqualTo("red-repair-scope");
    }

    [Test]
    [Arguments(2, "Windows sandbox initialization failure", false)]
    [Arguments(2, "Failed: 1", false)]
    [Arguments(1, "Build FAILED error CS1002: AssertionException", false)]
    [Arguments(1, "CalcTests.cs(5,3): error TUnitAssertions0015: AssertionException", false)]
    [Arguments(0, "AssertionException: Expected to be false", false)]
    [Arguments(2, "OtherTests.cs: AssertionException: Expected to be false", false)]
    [Arguments(2, "CalcTests.cs: TUnit.Engine.Exceptions.TestFailedException: [Test Failure] AssertionException", true)]
    public async Task OnlyBehavioralAssertionFailuresCanProveRedAsync(int exitCode, string output, bool expected)
    {
        var result = DeterministicTaskVerificationRunner.ConfirmsBehavioralFailure(exitCode, output, "", ["tests/CalcTests.cs",]);
        await Assert.That(result).IsEqualTo(expected);
    }

    [Test]
    [Arguments(false, false, false, false)]
    [Arguments(true, false, false, false)]
    [Arguments(false, true, false, false)]
    [Arguments(false, false, true, false)]
    [Arguments(false, false, false, true)]
    public async Task CodeTddWorkflowRequiresBehavioralRedFailureBeforeGreenAsync(
        bool ownerRework, bool missingScript, bool retryRefactor, bool unexpectedCommit)
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        if (ownerRework)
        {
            await fixture.Service.UpdateScopeSettingsAsync(new WorkspaceSettingsScope(fixture.Root),
                new WorkspaceScopeOverrides(RequireDeliveryApproval: true), CancellationToken.None).ConfigureAwait(false);
        }

        var reviewRework = !ownerRework && !retryRefactor && !missingScript && !unexpectedCommit;
        var reviewCalls = 0;
        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.RunHook = (req, _) =>
        {
            if (req.Prompt.Contains("Task Completeness", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"isComplete\":true,\"summary\":\"Complete\",\"issues\":[]}"));
            }

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                if (reviewRework && ++reviewCalls == 1)
                {
                    return Task.FromResult(CompletedResult(
                        """{"verdict":"SliceRework","summary":"Allow deselection","findings":[]}"""));
                }

                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}"));
            }

            var feature = new TaskWorkflowSlicePlanPayload(
                "Add feature", "Implement Calc", ["c1",], ["src/Calc.cs", "tests/CalcTests.cs",]);
            var extra = feature with { Title = "Extend feature", };
            var plan = new TaskWorkflowPlanPayload(
                "CodeTdd",
                "TDD slice",
                ["src/Calc.cs", "tests/CalcTests.cs",],
                ownerRework ? [feature, extra,] : [feature,]);
            return Task.FromResult(CompletedResult(
                JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload)));
        };

        var writeStep = 0;
        var repairs = 0;
        var simulateStartupFailure = true;
        var interruptRework = reviewRework;
        var refactorRounds = 0;
        runtimeFixture.WriteRunHook = async (request, ct) =>
        {
            await Assert.That(request.Prompt).Contains("Leave verification to the harness");
            if (request.Prompt.StartsWith("Fix only the compiler", StringComparison.Ordinal))
            {
                await Assert.That(request.ResumeSessionId).IsEqualTo("developer-3");
                await Assert.That(request.Prompt).Contains("error RCS1016");
                var file = Path.Combine(request.WorkingDirectory, "src", "Calc.cs");
                await File.AppendAllTextAsync(file, "// fixed build\n", ct).ConfigureAwait(false);
                if (unexpectedCommit)
                {
                    await RunGitAsync(request.WorkingDirectory, ["commit", "--allow-empty", "-m", "Unexpected commit",])
                        .ConfigureAwait(false);
                }

                return CompletedResult("Fixed the build.") with { SessionId = request.ResumeSessionId, };
            }

            if (request.Prompt.Contains("TDD REFACTOR", StringComparison.Ordinal))
            {
                refactorRounds++;
                if (retryRefactor && refactorRounds == 2)
                {
                    await Assert.That(request.ResumeSessionId).IsNull();
                    await Assert.That(request.Prompt).Contains("Refactor regression");
                    await Assert.That(request.Prompt).DoesNotContain("The previous check passed");
                    var file = Path.Combine(request.WorkingDirectory, "src", "Calc.cs");
                    await File.AppendAllTextAsync(file, "// corrected\n", ct).ConfigureAwait(false);
                    return CompletedResult("Corrected.") with { SessionId = "repair", };
                }

                await Assert.That(request.Prompt).DoesNotContain("Refactor regression");
                await Assert.That(request.ResumeSessionId).IsEqualTo(
                    retryRefactor && refactorRounds == 3 ? "repair" : $"developer-{writeStep}");
                if (!ownerRework && refactorRounds == 1)
                {
                    var implementation = Path.Combine(request.WorkingDirectory, "src", "Calc.cs");
                    await File.AppendAllTextAsync(implementation, "// simplified\n", ct).ConfigureAwait(false);
                    return CompletedResult("Simplified.") with { SessionId = request.ResumeSessionId, };
                }

                return CompletedResult("No further changes.") with { SessionId = request.ResumeSessionId, };
            }

            if (request.Prompt.StartsWith("Fix the compiler or analyzer errors", StringComparison.Ordinal))
            {
                repairs++;
                await Assert.That(request.Prompt).Contains("error CS1002");
                await Assert.That(request.ResumeSessionId).IsEqualTo("red-1");
                await Assert.That(request.Prompt).Contains("test files only");
                return CompletedResult("Repaired test syntax.") with { SessionId = request.ResumeSessionId, };
            }

            if (simulateStartupFailure)
            {
                simulateStartupFailure = false;
                return CompletedResult(ownerRework
                    ? "CreateProcess: app runtime provisioning service is unavailable; refusing helper fallback"
                    : "Blocked by the workspace sandbox. PowerShell repeatedly failed during initialization.");
            }

            if (writeStep == 0)
            {
                await Assert.That(request.Prompt).Contains("Retry with the same permissions");
            }

            if (writeStep == 1)
            {
                await Assert.That(request.Prompt).Contains("error CS1002");
            }

            if (writeStep == 3 && reviewRework)
            {
                await Assert.That(request.ResumeSessionId).IsNull();
                await Assert.That(request.Prompt).Contains("Allow deselection");
                if (interruptRework)
                {
                    interruptRework = false;
                    return CompletedResult("Blocked by the workspace sandbox. PowerShell repeatedly failed during initialization.");
                }
            }

            writeStep++;
            if (writeStep is 1 or 2 || (writeStep == 4 && ownerRework))
            {
                var testPath = Path.Combine(request.WorkingDirectory, "tests", "CalcTests.cs");
                Directory.CreateDirectory(Path.GetDirectoryName(testPath)!);
                await File.WriteAllTextAsync(testPath, $"// red attempt {writeStep}\n", ct).ConfigureAwait(false);
                await Assert.That(request.ArchiveSessionAfterCompletion).IsFalse();
                await Assert.That(request.SessionTitle).StartsWith("[DevAgents] Task #");
                return CompletedResult($"Red attempt {writeStep}") with { SessionId = $"red-{writeStep}", };
            }

            if (writeStep is 3 or 5)
            {
                await Assert.That(request.ResumeSessionId).IsEqualTo($"red-{writeStep - 1}");
                await Assert.That(runtimeFixture.ArchivedSessions).DoesNotContain($"red-{writeStep - 1}");
            }

            if (writeStep == 6)
            {
                await Assert.That(request.ResumeSessionId).IsEqualTo("developer-5");
                await Assert.That(request.Prompt).Contains("Use the compact layout.");
            }

            var srcPath = Path.Combine(request.WorkingDirectory, "src", "Calc.cs");
            Directory.CreateDirectory(Path.GetDirectoryName(srcPath)!);
            await File.WriteAllTextAsync(srcPath, $"// green impl {writeStep}\n", ct).ConfigureAwait(false);
            return CompletedResult($"Green implementation {writeStep}") with { SessionId = $"developer-{writeStep}", };
        };

        if (!missingScript)
        {
            // The initial project preview did not yet include the script discovered at dispatch.
            fixture.SetupTreePaths = ["README.md", "build/verify.ps1",];
        }

        var scripted = new FakeTaskVerificationRunner(retryRefactor || unexpectedCommit);
        ITaskVerificationRunner verifier = missingScript ? new DeterministicTaskVerificationRunner() : scripted;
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

        var archiving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runtimeFixture.ArchiveHook = session =>
        {
            if (session != "red-1")
            {
                return Task.CompletedTask;
            }

            archiving.TrySetResult();
            return release.Task.WaitAsync(TimeSpan.FromSeconds(15));
        };

        await tasks.ControlAsync(project, created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        if (missingScript)
        {
            await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
        }
        else
        {
            await archiving.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        }

        await Assert.That(coordinator.LastError).IsNull();

        // NeedsInput is visible before the previous Developer session finishes archiving.
        var afterFirstRun = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var firstRed = afterFirstRun.Tasks.Single(t => t.Id == created.Id).WorkflowRevisions![^1].Slices[0].Stages
            .Single(s => s.Kind == TaskWorkflowStageKind.Test);
        await Assert.That(firstRed.Attempts.Count).IsEqualTo(1);
        await Assert.That(firstRed.Attempts[0].State).IsEqualTo(TaskWorkflowAttemptState.NeedsInput);

        if (missingScript)
        {
            var check = firstRed.Attempts.Single();
            await Assert.That(check.Actor).IsEqualTo(TaskWorkflowActor.Harness);
            await Assert.That(check.Evidence.Single().ArtifactReference).IsEqualTo("red-no-script");
            await Assert.That(check.Evidence.Single().RequiresExplicitRetry).IsTrue();
            await Assert.That(writeStep).IsEqualTo(0);
            await Assert.That(simulateStartupFailure).IsTrue();
            return;
        }

        await Assert.That(repairs).IsEqualTo(1);
        await Assert.That(firstRed.Attempts[0].Summary).Contains("error CS1002");
        await Assert.That(scripted.RedScript).IsEqualTo("build/verify.ps1");

        var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.WorkflowChanged += (_, args) =>
        {
            if (args.ProgressMessage != "Retry")
            {
                return;
            }

            saved.TrySetResult();
        };
        var retry = tasks.RespondToNeedsInputAsync(fixture.Root, projectStateId, project, created.Id, "Retry", CancellationToken.None);
        try
        {
            await saved.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await Assert.That(retry.IsCompleted).IsFalse();
        }
        finally
        {
            release.TrySetResult();
        }

        await retry.ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();

        if (retryRefactor || reviewRework)
        {
            await tasks.RespondToNeedsInputAsync(fixture.Root, projectStateId, project, created.Id, "Retry", CancellationToken.None)
                .ConfigureAwait(false);
            await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(coordinator.LastError).IsNull();
        }

        var loaded = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var finalTask = loaded.Tasks.Single(t => t.Id == created.Id);
        var slice = finalTask.WorkflowRevisions![^1].Slices[0];
        var redStage = slice.Stages.Single(s => s.Kind == TaskWorkflowStageKind.Test);
        var greenStage = slice.Stages.Single(s => s.Kind == TaskWorkflowStageKind.Implementation);
        await Assert.That(redStage.Attempts.Count).IsEqualTo(3);
        await Assert.That(redStage.Attempts[0].State).IsEqualTo(TaskWorkflowAttemptState.NeedsInput);
        await Assert.That(redStage.Attempts[1].Actor).IsEqualTo(TaskWorkflowActor.Human);
        await Assert.That(redStage.Attempts[2].State).IsEqualTo(TaskWorkflowAttemptState.Passed);
        if (unexpectedCommit)
        {
            await Assert.That(greenStage.Attempts[^1].State).IsEqualTo(TaskWorkflowAttemptState.NeedsInput);
            await Assert.That(greenStage.Attempts[^1].Summary).Contains("HEAD changed during build repair");
            await Assert.That(scripted.RepairScopes.Count).IsEqualTo(1);
            return;
        }

        await Assert.That(greenStage.Attempts[^1].State).IsEqualTo(TaskWorkflowAttemptState.Passed);
        var verificationStages = slice.Stages.Where(stage => stage.Kind == TaskWorkflowStageKind.Verification).ToArray();
        await Assert.That(verificationStages.Length).IsEqualTo(2);
        var greenChecks = verificationStages[0].Attempts;
        await Assert.That(greenChecks.Count).IsEqualTo(reviewRework || retryRefactor ? 2 : 1);
        if (retryRefactor)
        {
            await Assert.That(scripted.RepairScopes[0]!.Single()).IsEqualTo("src/Calc.cs");
            await Assert.That(scripted.RepairScopes[1]).IsNull();
            await Assert.That(greenChecks[0].State).IsEqualTo(TaskWorkflowAttemptState.ChangesRequested);
            await Assert.That(greenChecks[0].Evidence.Single().RequiresExplicitRetry).IsFalse();
            await Assert.That(greenChecks[1].Evidence.Single().VerifiedAttemptId).IsEqualTo(greenStage.Attempts[^1].AttemptId);
        }

        await Assert.That(greenChecks.Skip(retryRefactor ? 1 : 0).All(check => check.State == TaskWorkflowAttemptState.Passed)).IsTrue();
        var refactor = slice.Stages.Single(stage => stage.Kind == TaskWorkflowStageKind.Refactoring);
        var expectedRounds = retryRefactor || reviewRework ? 3 : 2;
        await Assert.That(refactor.Attempts.Count).IsEqualTo(ownerRework ? 1 : expectedRounds);
        var checks = verificationStages[1].Attempts;
        await Assert.That(checks.Count).IsEqualTo(refactor.Attempts.Count + (retryRefactor ? 1 : 0));
        await Assert.That(checks.Skip(retryRefactor ? 2 : 0).All(item => item.State == TaskWorkflowAttemptState.Passed)).IsTrue();
        await Assert.That(refactorRounds).IsEqualTo(expectedRounds);
        if (!ownerRework)
        {
            await Assert.That(finalTask.IsDone).IsTrue();
            return;
        }

        await Assert.That(writeStep).IsEqualTo(5);
        await Assert.That(runtimeFixture.ArchivedSessions).DoesNotContain("developer-5");
        var requestId = finalTask.Delivery!.ApprovalRequestId!.Value;
        await tasks.DecideDeliveryAsync(fixture.Root, projectStateId, project, created.Id, requestId,
            "Use the compact layout.", CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, created.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();
        var revised = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(writeStep).IsEqualTo(6);
        await Assert.That(revised.Tasks.Single().Delivery!.DeliveryTakeaway).Contains("Green implementation 6");
        await Assert.That(revised.Tasks.Single().Delivery!.SummaryMarkdown).DoesNotContain("ChangesRequested");
        await Assert.That(revised.Tasks.Single().Delivery!.DeliveryPhase).IsEqualTo("AwaitingApproval");
        await Assert.That(revised.Tasks.Single().Delivery!.ApprovalRequestId).IsNotEqualTo(requestId);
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
            .IsEqualTo(TaskDisplayStatus.Running);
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
            .IsEqualTo(TaskDisplayStatus.Failed);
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
            .IsEqualTo(TaskDisplayStatus.Running);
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
                    .IsEqualTo(TaskDisplayStatus.Queued);
                await Assert.That(browser.TaskDetailTab).IsEqualTo(4);

                gate.TrySetResult();
                await startTask.ConfigureAwait(true);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                await Assert.That(DevAgents.Desktop.Services.TaskStatusPresentation.Resolve(browser.SelectedTask!))
                    .IsEqualTo(TaskDisplayStatus.Running);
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

        public Task VerifyBranchAccessAsync(
            TaskPullRequestIdentity identity, int? number, string token, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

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
            TaskPullRequestIdentity identity, int pullRequestNumber, string? comment, string token,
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

    private sealed class FakeTaskVerificationRunner(bool retryRefactor) : ITaskVerificationRunner
    {
        private int _redCalls;

        public List<IReadOnlyList<string>?> RepairScopes { get; } = [];

        public string? RedScript { get; private set; }

        public Task<TaskVerificationOutcome> VerifyAsync(
            TaskVerificationRequest request, CancellationToken cancellationToken)
        {
            if (request.ExpectBehavioralFailure)
            {
                RedScript = request.RunScript ? request.VerificationScriptPath : null;
                _redCalls++;
                return _redCalls <= 2
                    ? Task.FromResult(new TaskVerificationOutcome(
                        false, "Compilation failed (not behavioral).", "verify-red-1", "error CS1002: ; expected",
                        VerifiedTestPaths: ["tests/CalcTests.cs",], CanRepairTestBuild: true))
                    : Task.FromResult(new TaskVerificationOutcome(
                        true, "Behavioral test failed as expected.", "verify-red-2"));
            }

            if (!retryRefactor || !request.IsSliceCheck)
            {
                return Task.FromResult(new TaskVerificationOutcome(true, "All checks passed.", "verify-pass"));
            }

            RepairScopes.Add(request.CodeRepairPaths);
            if (RepairScopes.Count == 1)
            {
                return Task.FromResult(new TaskVerificationOutcome(false, "Build failed", "verify-build",
                    "Calc.cs(1,1): error RCS1016: Use block body", CanRepairCodeBuild: true));
            }

            if (RepairScopes.Count == 3)
            {
                return Task.FromResult(new TaskVerificationOutcome(false, "Refactor regression", "verify-failed"));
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

        var legacy = await new FileTaskRepository().ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        var running = legacy.Tasks.Single().WorkflowRevisions!.Single().Stages.Single().Attempts.Single();
        await Assert.That(running.AttemptId).IsNull();
        var handle = new WorkflowAttemptHandle(projectStateId, project, created.Id, 1, 1, 1, running);
        var state = new TaskWorkflowStateStore(store, TimeProvider.System, agents, (_, _, _, _, _) => { });
        await Assert.That(() => state.CompleteAttemptAsync(handle, fixture.Checkout, TaskWorkflowAttemptState.Passed,
            "Stale success", [], null, null, CancellationToken.None)).Throws<WorkflowAttemptException>();

        var view = await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        var recovered = view.Tasks.Single(item => item.Task.Id == created.Id).Task;
        var attempt = recovered.WorkflowRevisions!.Single().Stages.Single().Attempts.Single();
        await Assert.That(attempt.State).IsEqualTo(TaskWorkflowAttemptState.Interrupted);
        await Assert.That(attempt.FinishedAt).IsNotNull();
        await Assert.That(attempt.Summary!).Contains("DevAgents stopped");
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

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runtimeFixture.RunHook = async (_, token) =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(token).ConfigureAwait(false);
            return runtimeFixture.Result;
        };
        var first = tasks.ValidateTaskAsync(fixture.Root, projectStateId, project, created.Id, CancellationToken.None);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            var duplicate = await tasks.ValidateTaskAsync(fixture.Root, projectStateId, project, created.Id, CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await Assert.That(duplicate.AlreadyRunning).IsTrue();
            await Assert.That(runtimeFixture.RunCalls).IsEqualTo(1);
        }
        finally
        {
            release.TrySetResult();
        }

        await Assert.That(() => first).Throws<InvalidDataException>();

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

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var item = new DevAgents.Desktop.ViewModels.TaskWorkflowStageItem(stage);
            await Assert.That(item.StageDescription).IsEqualTo(DevAgents.Desktop.Localization.Tasks.StageDescValidation);
            await Assert.That(item.OutcomeHeader).IsEqualTo(DevAgents.Desktop.Localization.Tasks.StageOutcomeFailure);
            await Assert.That(item.LatestSummaryText).IsEqualTo("Validation received an empty response.");
            await Assert.That(item.LatestExecutorText).IsEqualTo("Gemini · gemini-4-neon");
            await Assert.That(item.HasLatestRevision).IsFalse();
            await Assert.That(item.HasLatestEvidence).IsFalse();
            await Assert.That(item.HasMultipleAttempts).IsFalse();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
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