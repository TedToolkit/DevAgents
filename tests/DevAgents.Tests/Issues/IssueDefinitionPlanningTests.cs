// -----------------------------------------------------------------------
// <copyright file="IssueDefinitionPlanningTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.BulkActions;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;
using DevAgents.Application.Runtimes;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Issues;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests;

internal sealed class IssueDefinitionPlanningTests
{
    [Test]
    public async Task BulkPreparationSkipsChangedIssueAndPreparesSameBranchSiblingAsync()
    {
        using var fixture = new WorkspaceFixture();
        var first = fixture.Issues.Single();
        var second = first with { Id = 92, Number = 2, Url = new("https://github.com/owner/repo/issues/2"), };
        fixture.Issues = [first, second,];
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var observation = fixture.Service.State.Projects.Single();
        var stateId = observation.Registration.ProjectStateId;
        var targets = observation.Issues.Issues.Select(item => new BulkActionTarget(BulkTargetKind.Issue,
            project, item.Issue.Number, DefaultBranch: observation.Registration.LastKnownDefaultBranch,
            ProjectStateId: stateId, EntityId: item.Issue.Id, Issue: item.Issue, WorkspaceRoot: fixture.Root,
            IssueRevision: item.Revision)).ToArray();
        var service = new BulkActionService();
        var preview = service.Preview(targets).Single(action => action.Operation == BulkOperation.IssuePrepareOnly);
        await Assert.That(preview.EligibleCount).IsEqualTo(2);
        fixture.Issues = [first, second with { Body = "Changed after preview", },];
        var agent = CreateRuntime();
        using var runtime = agent.CreateService();
        var (_, tasks) = Services(fixture, agent, runtime);
        var reviews = new ReviewDetailDesktopTests.StubReviewWorkflowService(stateId, project,
            new NativePullRequest(3, 3, "Review", "Body", new("https://github.com/owner/repo/pull/3"), "open",
                "feature", "main", "sha", false, [], [], [], null, DateTimeOffset.UnixEpoch));
        var results = await service.ExecuteAsync(preview, true, tasks, reviews, TaskPreparationGranularity.Auto,
            null, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(results.Single(item => item.Target.Number == 1).Outcome).IsEqualTo(BulkActionOutcome.Succeeded);
        var skipped = results.Single(item => item.Target.Number == 2);
        await Assert.That(skipped.Outcome).IsEqualTo(BulkActionOutcome.Skipped);
        await Assert.That(skipped.Reason).IsEqualTo(BulkReason.CHANGED);
        await Assert.That(agent.RunCalls).IsEqualTo(1);
    }

    [Test]
    public async Task BulkMergeSkipsEntireGroupWhenOneIssueGainsCoverageAfterPreviewAsync()
    {
        using var fixture = new WorkspaceFixture();
        var first = fixture.Issues.Single();
        var second = first with { Id = 92, Number = 2, Url = new("https://github.com/owner/repo/issues/2"), };
        fixture.Issues = [first, second,];
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var observation = fixture.Service.State.Projects.Single();
        var stateId = observation.Registration.ProjectStateId;
        var targets = observation.Issues.Issues.Select(item => new BulkActionTarget(BulkTargetKind.Issue,
            project, item.Issue.Number, DefaultBranch: observation.Registration.LastKnownDefaultBranch,
            ProjectStateId: stateId, EntityId: item.Issue.Id, Issue: item.Issue, WorkspaceRoot: fixture.Root,
            IssueRevision: item.Revision, Granularity: TaskPreparationGranularity.MergeIntoOne)).ToArray();
        var service = new BulkActionService();
        var preview = service.Preview(targets).Single(action => action.Operation == BulkOperation.IssuePrepareOnly);
        await Assert.That(preview.EligibleCount).IsEqualTo(2);
        var agent = CreateRuntime();
        using var runtime = agent.CreateService();
        var (_, tasks) = Services(fixture, agent, runtime);
        var source = observation.Issues.Issues.Single(item => item.Issue.Number == 2).Reference;
        await tasks.PrepareAsync(project, [source,], false, CancellationToken.None).ConfigureAwait(false);
        var reviews = new ReviewDetailDesktopTests.StubReviewWorkflowService(stateId, project,
            new NativePullRequest(3, 3, "Review", "Body", new("https://github.com/owner/repo/pull/3"), "open",
                "feature", "main", "sha", false, [], [], [], null, DateTimeOffset.UnixEpoch));
        var results = await service.ExecuteAsync(preview, true, tasks, reviews, TaskPreparationGranularity.MergeIntoOne,
            null, CancellationToken.None).ConfigureAwait(false);
        var sibling = results.Single(item => item.Target.Number == 1);
        var covered = results.Single(item => item.Target.Number == 2);
        await Assert.That(sibling.Outcome).IsEqualTo(BulkActionOutcome.Skipped);
        await Assert.That(sibling.Reason).IsEqualTo(BulkReason.CHANGED);
        await Assert.That(covered.Outcome).IsEqualTo(BulkActionOutcome.Skipped);
        await Assert.That(covered.Reason).IsEqualTo(BulkReason.COVERED);
        await Assert.That(agent.RunCalls).IsEqualTo(1);
    }

    [Test]
    public async Task StartupFailureBeforeFirstAttemptIsVisibleAfterReopeningAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var observation = fixture.Service.State.Projects.Single();
        var stateId = observation.Registration.ProjectStateId;
        var agent = CreateRuntime();
        using var runtime = agent.CreateService();
        var (_, tasks) = Services(fixture, agent, runtime);
        var prepared = await tasks.PrepareAsync(project, [observation.Issues.Issues.Single().Reference,], true,
            CancellationToken.None).ConfigureAwait(false);
        var id = prepared.TaskIds.Single();
        using var coordinator = new TaskWorkflowExecutionCoordinator(fixture.Service,
            new FileTaskRepository(Path.Combine(fixture.Root, "task-state")), agent.CreateWorkflow(runtime),
            new GitTaskWorktreeManager(), new DeterministicTaskVerificationRunner(), TimeProvider.System);
        const string reason = "Refresh the native Issues before preparing Tasks.";
        await coordinator.StartOrResumeAsync(fixture.Root, stateId, project, id,
            (_, _, _, _, _, _) => throw new InvalidOperationException(reason), CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(stateId, id, CancellationToken.None).ConfigureAwait(false);

        var executor = new RecordingExecutor();
        var (_, reopened) = Services(fixture, agent, runtime, executor);
        await reopened.ReconcileAfterRestartAsync(project, CancellationToken.None).ConfigureAwait(false);
        var row = (await reopened.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single();
        await Assert.That(Desktop.Services.TaskStatusPresentation.Resolve(row)).IsEqualTo(TaskDisplayStatus.Failed);
        var stage = row.Task.WorkflowRevisions!.Single().Stages.Single();
        await Assert.That(stage.Attempts.Single().Summary).IsEqualTo(reason);
        var displayed = await DesktopHeadlessAppBuilder.DispatchAsync(
            () => Task.FromResult(new Desktop.ViewModels.TaskWorkflowStageItem(stage).LatestSummaryText), CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(displayed).IsEqualTo(reason);
        await Assert.That(row.CanQueue).IsTrue();
        await Assert.That(executor.Started).IsEmpty();
        await reopened.QueueAsync(project, id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(executor.Started.Single()).IsEqualTo(id);
        await coordinator.StartOrResumeAsync(fixture.Root, stateId, project, id,
            (_, _, _, _, _, _) => throw new InvalidOperationException("Second failure."), CancellationToken.None)
            .ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(stateId, id, CancellationToken.None).ConfigureAwait(false);
        var second = (await reopened.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single().Task;
        await Assert.That(second.ControlHistory!.Count).IsEqualTo(2);
        await Assert.That(second.WorkflowRevisions!.Count).IsEqualTo(2);
        await Assert.That(second.WorkflowRevisions[^1].Stages.Single().Attempts.Single().Summary).IsEqualTo("Second failure.");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task StartupRecoveryChecksTargetAndDispatchesOnlyPendingStartsOnceAsync(bool changedTarget)
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var selection = fixture.Service.State.Projects.Single().Issues.Issues.Single().Reference;
        var agent = CreateRuntime();
        using var runtime = agent.CreateService();
        var (_, tasks) = Services(fixture, agent, runtime);
        var prepared = await tasks.PrepareAsync(project, [selection,], true, CancellationToken.None).ConfigureAwait(false);
        var id = prepared.TaskIds.Single();
        if (changedTarget)
        {
            fixture.TargetRevisionOverride = new('c', 40);
        }

        var executor = new RecordingExecutor();
        var (_, reopened) = Services(fixture, agent, runtime, executor);
        await reopened.ReconcileAfterRestartAsync(project, CancellationToken.None).ConfigureAwait(false);
        await reopened.ReconcileAfterRestartAsync(project, CancellationToken.None).ConfigureAwait(false);
        var row = (await reopened.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single();
        await Assert.That(row.Task.ControlHistory!.Count).IsEqualTo(1);
        await Assert.That(row.Task.WorkflowRevisions ?? []).IsEmpty();
        await Assert.That(executor.Started.Single()).IsEqualTo(id);
        var now = row.Task.ControlHistory![^1].At.AddSeconds(1);
        var proof = new TaskWorkflowAttempt(1, TaskWorkflowAttemptState.Passed, TaskWorkflowActor.Harness, now, now,
            "verified", "Validation complete", []);
        var validation = new TaskWorkflowStage(1, "Validation", TaskWorkflowStageKind.Validation, [proof,]);
        var revision = new TaskWorkflowRevision(1, row.Task.Current.Revision, [validation,], []);
        var validated = row.Task with { WorkflowRevisions = [revision,], };
        await Assert.That(TaskPreparationService.IsPendingStart(validated, [validated,])).IsTrue();
        var writer = validation with { Kind = TaskWorkflowStageKind.Implementation, };
        var written = validated with { WorkflowRevisions = [revision with { Stages = [writer,], },], };
        await Assert.That(TaskPreparationService.IsPendingStart(written, [written,])).IsFalse();
        var stopped = writer with { Attempts = [proof with { State = TaskWorkflowAttemptState.Interrupted, },], };
        var interrupted = validated with { WorkflowRevisions = [revision with { Stages = [stopped,], },], };
        await Assert.That(TaskStatusSnapshot.Resolve(interrupted)).IsEqualTo(TaskDisplayStatus.Paused);
        await Assert.That(TaskPreparationService.IsPendingStart(interrupted, [interrupted,])).IsFalse();
        await tasks.ControlAsync(project, id, TaskControlAction.Pause, CancellationToken.None).ConfigureAwait(false);
        var nextExecutor = new RecordingExecutor();
        var (_, paused) = Services(fixture, agent, runtime, nextExecutor);
        await paused.ReconcileAfterRestartAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(nextExecutor.Started).IsEmpty();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task StartupWaitSurvivesRestartAndFollowsTheSameBranchAsync(bool pause)
    {
        using var fixture = new WorkspaceFixture();
        fixture.Issues = [fixture.Issues.Single() with { Body = "Frozen operation list: A, B, C", },];
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var observation = fixture.Service.State.Projects.Single();
        var stateId = observation.Registration.ProjectStateId;
        var agent = CreateRuntime();
        using var runtime = agent.CreateService();
        var (_, tasks) = Services(fixture, agent, runtime);
        var prepared = await tasks.PrepareAsync(project, [observation.Issues.Issues.Single().Reference,], true,
            CancellationToken.None).ConfigureAwait(false);
        var id = prepared.TaskIds.Single();
        await tasks.ControlAsync(project, id, TaskControlAction.Pause, CancellationToken.None).ConfigureAwait(false);
        fixture.TargetRevisionOverride = new('c', 40);
        var prompts = new List<string>();
        agent.RunHook = (request, _) =>
        {
            prompts.Add(request.Prompt);
            return Task.FromResult(agent.Result with
            {
                FinalResponse = request.Prompt.Contains("Task Completeness Validation", StringComparison.Ordinal)
                    ? """{"isComplete":true,"summary":"Validated cleanly","issues":[]}"""
                    : """{"ownerQuestion":"Which edition should the guide cover?"}""",
            });
        };
        fixture.Failure = new("Retry shortly", false, true, DateTimeOffset.UtcNow.AddMilliseconds(300));
        await fixture.Service.RefreshAsync(project, CancellationToken.None).ConfigureAwait(false);
        fixture.Failure = null;
        fixture.IssueStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.IssueGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        try
        {
            await tasks.QueueAsync(project, id, token).ConfigureAwait(false);
            var queued = (await tasks.ReadLocalAsync(project, token).ConfigureAwait(false)).Tasks.Single();
            await Assert.That(queued.Task.ControlHistory!.Select(item => item.Action).SequenceEqual(
                [TaskControlAction.Start, TaskControlAction.Pause, TaskControlAction.Start,])).IsTrue();
            await Assert.That(queued.Task.QueueOrder).IsEqualTo(1);
            using var executor = new TaskWorkflowExecutionCoordinator(fixture.Service,
                new FileTaskRepository(Path.Combine(fixture.Root, "task-state")), agent.CreateWorkflow(runtime),
                new GitTaskWorktreeManager(), new DeterministicTaskVerificationRunner(), TimeProvider.System);
            var (_, reopened) = Services(fixture, agent, runtime, executor);
            await reopened.ReconcileAfterRestartAsync(project, token).ConfigureAwait(false);
            await fixture.IssueStarted.Task.WaitAsync(token).ConfigureAwait(false);
            var waiting = (await reopened.ReadLocalAsync(project, token).ConfigureAwait(false)).Tasks.Single();
            await Assert.That(waiting.Task.WorkflowRevisions ?? []).IsEmpty();
            await Assert.That(Desktop.Services.TaskStatusPresentation.Resolve(waiting)).IsEqualTo(TaskDisplayStatus.Queued);
            if (pause)
            {
                await reopened.ControlAsync(project, id, TaskControlAction.Pause, token).ConfigureAwait(false);
                var paused = (await reopened.ReadLocalAsync(project, token).ConfigureAwait(false)).Tasks.Single();
                await Assert.That(paused.Status).IsEqualTo(PreparedTaskStatus.Paused);
                await Assert.That(paused.Task.WorkflowRevisions ?? []).IsEmpty();
                return;
            }

            fixture.GuidanceRevisionAvailable = false;
            fixture.FetchRevisionSucceeds = true;
            fixture.TargetRevisionAfterFetch = new('d', 40);
            fixture.IssueGate.TrySetResult();
            await executor.WaitForIdleAsync(stateId, id, token).ConfigureAwait(false);
            await Assert.That(executor.LastError).IsNull();
            var ready = (await reopened.ReadLocalAsync(project, token).ConfigureAwait(false)).Tasks.Single().Task;
            await Assert.That(fixture.FetchedRevision).IsEqualTo(new string('c', 40));
            await Assert.That(fixture.TargetRevisionOverride).IsEqualTo(new string('d', 40));
            await Assert.That(fixture.PlanningRevisions[^1]).IsEqualTo(fixture.TargetRevisionOverride);
            await Assert.That(ready.Current.PlanningRevision).IsEqualTo(new string('a', 40));
            var stages = ready.WorkflowRevisions!.Single().Stages;
            await Assert.That(stages.Select(item => item.Attempts.Single().CandidateRevision!))
                .IsEquivalentTo([fixture.TargetRevisionOverride, fixture.TargetRevisionOverride,]);
            await Assert.That(stages[^1].Attempts.Single().State).IsEqualTo(TaskWorkflowAttemptState.NeedsInput);
            await Assert.That(prompts.Count).IsGreaterThanOrEqualTo(2);
            foreach (var prompt in prompts)
            {
                await Assert.That(prompt).Contains("Frozen operation list: A, B, C");
            }
        }
        finally
        {
            fixture.IssueGate.TrySetResult();
        }
    }

    [Test]
    public async Task StartupIssueSyncFailurePreservesProviderReasonAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var observation = fixture.Service.State.Projects.Single();
        var agent = CreateRuntime();
        using var runtime = agent.CreateService();
        var (_, tasks) = Services(fixture, agent, runtime);
        var prepared = await tasks.PrepareAsync(project, [observation.Issues.Issues.Single().Reference,], true,
            CancellationToken.None).ConfigureAwait(false);
        const string reason = "Access to Issue metadata denied.";
        fixture.Failure = new(reason, false, false);
        await fixture.Service.RefreshAsync(project, CancellationToken.None).ConfigureAwait(false);
        using var coordinator = new TaskWorkflowExecutionCoordinator(fixture.Service,
            new FileTaskRepository(Path.Combine(fixture.Root, "task-state")), agent.CreateWorkflow(runtime),
            new GitTaskWorktreeManager(), new DeterministicTaskVerificationRunner(), TimeProvider.System);
        var (_, reopened) = Services(fixture, agent, runtime, coordinator);
        await reopened.ReconcileAfterRestartAsync(project, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(observation.Registration.ProjectStateId, prepared.TaskIds.Single(), CancellationToken.None)
            .ConfigureAwait(false);
        var view = await reopened.ReadLocalAsync(project, CancellationToken.None).ConfigureAwait(false);
        var row = view.Tasks.Single();
        await Assert.That(row.Task.WorkflowRevisions!.Single().Stages.Single().Attempts.Single().Summary).IsEqualTo(reason);
        await Assert.That(Desktop.Services.TaskStatusPresentation.Resolve(row)).IsEqualTo(TaskDisplayStatus.Failed);
    }

    [Test]
    public async Task ConcurrentDeliveryRefreshAndStartupDoNotDispatchAnAcceptedStartTwiceAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var selection = fixture.Service.State.Projects.Single().Issues.Issues.Single().Reference;
        var agent = CreateRuntime();
        using var runtime = agent.CreateService();
        var (_, tasks) = Services(fixture, agent, runtime);
        var prepared = await tasks.PrepareAsync(project, [selection,], true, CancellationToken.None).ConfigureAwait(false);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = new RecordingExecutor() { AcceptStart = release.Task, };
        var (_, reopened) = Services(fixture, agent, runtime, executor);
        var restart = reopened.ReconcileAfterRestartAsync(project, CancellationToken.None);
        await executor.Dispatched.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        var refresh = reopened.RefreshOpenDeliveriesAsync(project, CancellationToken.None);

        // Keep the executor in the window between receiving Start and reporting IsRunning.
        await Task.Delay(250).ConfigureAwait(false);
        release.TrySetResult();
        await Task.WhenAll(restart, refresh).ConfigureAwait(false);
        await Assert.That(executor.Started.ToArray()).IsEquivalentTo([prepared.TaskIds.Single(),]);
    }

    [Test]
    public async Task StartupRecoveryUsesSavedQueueOrderAndSkipsCancelledTasksAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var agent = CreateRuntime();
        using var runtime = agent.CreateService();
        var (_, tasks) = Services(fixture, agent, runtime);
        var ids = new List<int>();
        for (var i = 0; i < 4; i++)
        {
            var created = await tasks.CreateManualTaskAsync(fixture.Root, stateId, project,
                new TaskCreateRequest($"Write guide {i}", "Documentation", "Create guide", "Documentation update",
                    [$"docs/guide{i}.md",], [], [new TaskCriterion("c1", "Guide exists", "Check links", TaskCriterionKind.Outcome),],
                    "main", "Updated guide"), CancellationToken.None).ConfigureAwait(false);
            ids.Add(created.Id);
        }

        foreach (var id in ids.Skip(1).Reverse())
        {
            await tasks.QueueAsync(project, id, CancellationToken.None).ConfigureAwait(false);
        }

        await tasks.ControlAsync(project, ids[2], TaskControlAction.Cancel, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        var executor = new RecordingExecutor(expectedStarts: 2);
        var (_, reopened) = Services(fixture, agent, runtime, executor);
        await DesktopHeadlessAppBuilder.DispatchAsync(async () =>
        {
            using var appearance = new AppearanceFixture().CreateService();
            var model = new Desktop.ViewModels.WorkspaceViewModel(new DesktopChatFixture(), runtime, fixture.Service,
                appearance, reopened);
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                await executor.Dispatched.Task.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(true);
                await model.Browser.WaitForPendingRefreshWorkAsync().ConfigureAwait(true);
                return true;
            }
            finally
            {
                await model.StopAsync().ConfigureAwait(true);
                await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(true);
            }
        }, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(executor.Started.Count).IsEqualTo(2);
        await Assert.That(executor.Started.SequenceEqual([ids[3], ids[1],])).IsTrue();
    }

    [Test]
    public async Task PrepareSelectedIssuesBatchesByTargetBranchAsync()
    {
        using var fixture = new WorkspaceFixture();
        var first = fixture.Issues.Single() with
        {
            Title = "Show annotation highlights",
            Body = "Target branch: main\nKeep annotated passages highlighted and locate their annotations on click.",
        };
        var second = first with
        {
            Id = 92,
            Number = 2,
            Url = new("https://github.com/owner/repo/issues/2"),
            Title = "Automatically save annotations",
            Body = "Target branch: main\nSave edits and deletions without a confirmation button.",
        };
        var third = first with
        {
            Id = 93,
            Number = 3,
            Url = new("https://github.com/owner/repo/issues/3"),
            Title = "Show the target branch in Task definitions",
            Body = "Expose the verified target branch beside the definition.",
            Fields = [new(23, "Target branch", "text", "release"),],
        };
        fixture.Issues = [first, second, third,];
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var selected = fixture.Service.State.Projects.Single().Issues.Issues.Select(item => item.Reference).ToArray();
        var runtimeFixture = CreateRuntime();
        using var runtime = runtimeFixture.CreateService();
        var (_, tasks) = Services(fixture, runtimeFixture, runtime);
        var results = await tasks.PrepareGroupedAsync(project, selected, false, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(results.Count).IsEqualTo(2);
        await Assert.That(results.All(item => item.Status == PreparationStatus.Prepared)).IsTrue();
        await Assert.That(results.Single(item => item.EffectiveTarget == "main").TaskIds.Count).IsEqualTo(2);
        await Assert.That(results.Single(item => item.EffectiveTarget == "release").TaskIds.Count).IsEqualTo(1);
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(2);
        await Assert.That(fixture.PlanningRevisions).IsEquivalentTo([new string('a', 40), new string('b', 40),]);
        var readsBefore = fixture.Reads;
        var view = await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.Reads - readsBefore).IsEqualTo(1);
        await Assert.That(view.Tasks.Count).IsEqualTo(3);
        foreach (var task in view.Tasks)
        {
            await Assert.That(task.Task.QueueOrder).IsNull();
            var sample = JsonSerializer.Serialize(task.Task.Current, PlannerJsonContext.Default.TaskDefinition);
            await Console.Out.WriteLineAsync("PREPARE_SAMPLE: " + sample).ConfigureAwait(false);
        }
    }

    [Test]
    public async Task IssueTargetBranchIgnoresExamplesAndDetectsConflictingDeclarationsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var issue = fixture.Issues.Single() with
        {
            Body = "- **目标分支：** `development`\r\n\r\n```text\r\nTarget branch: release\r\n```",
        };
        await Assert.That(IssueTargetBranch.Resolve(issue, "main")).IsEqualTo(("development", (string?)null));
        var conflict = issue with { Fields = [new(1, "Target branch", "text", "release"),], };
        await Assert.That(IssueTargetBranch.Resolve(conflict, "main").Diagnostic).IsNotNull();
        await Assert.That(IssueTargetBranch.Resolve(issue with { Body = "No target specified", }, "main"))
            .IsEqualTo(("main", (string?)null));
    }

    [Test]
    public async Task BindsPersistedDefinitionAndReusesCoverageAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = CreateRuntime();
        using var runtime = runtimeFixture.CreateService();
        var (issues, tasks) = Services(fixture, runtimeFixture, runtime);
        var result = await tasks.PrepareAsync(project, [source.Reference,], false, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(PreparationStatus.Prepared);
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(1);
        var managed = (await issues.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Single();
        var definition = managed.Current!;
        var expected = IssueDefinitionPlanning.Reference(definition);
        var task = (await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single().Task;
        await Assert.That(task.Id).IsEqualTo(1);
        await Assert.That(task.Reference).IsEqualTo("&1");
        await Assert.That(task.LegacyId).IsNull();
        await Assert.That(task.Current.Scope.Count).IsEqualTo(0);
        await Assert.That(task.Current.Deliverable).IsEqualTo("");
        await Assert.That(task.Current.AcceptanceCriteria.Select(item => item.Outcome))
            .IsEquivalentTo(definition.AcceptanceCriteria.Select(item => item.Outcome));
        await Assert.That(task.Current.Sources.Single().Definition).IsEqualTo(expected);
        await Assert.That(task.Current.Sources.Single().Coverage.Select(item => item.RequirementId))
            .IsEquivalentTo(definition.Requirements.Select(item => item.Id));
        await Assert.That(result.Receipts!.Single().Sources.Single().Definition).IsEqualTo(expected);

        var (reopenedIssues, reopenedTasks) = Services(fixture, runtimeFixture, runtime);
        await Assert.That(() => reopenedTasks.PrepareAsync(project, [source.Reference,], true, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(1);
        var reopened = (await reopenedIssues.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Single();
        await Assert.That(reopened.Definitions.Count).IsEqualTo(1);
        await Assert.That(IssueDefinitionPlanning.Reference(reopened.Current!)).IsEqualTo(expected);
        var view = await reopenedTasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(view.Tasks.Single().Task.Current.Sources.Single().Definition).IsEqualTo(expected);
        await Assert.That(view.Tasks.Single().Task.QueueOrder).IsNull();
        await Assert.That(view.Preparations.Single().Receipts!.Single().Sources.Single().Definition).IsEqualTo(expected);
    }

    [Test]
    public async Task ChangedIssueCanBePreparedOnceWithoutReplacingHistoryAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var agent = CreateRuntime();
        using var runtime = agent.CreateService();
        var (_, service) = Services(fixture, agent, runtime);
        var original = await service.PrepareAsync(project, [source.Reference,], false, CancellationToken.None).ConfigureAwait(false);
        fixture.Issues = [source.Issue with { Body = "Changed requirements", },];
        await fixture.Service.RefreshAsync(project, CancellationToken.None).ConfigureAwait(false);
        var changed = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var retry = await service.PrepareAsync(project, [changed.Reference,], false, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(retry.Diagnostic).IsNull();
        await Assert.That(retry.Status).IsEqualTo(PreparationStatus.Prepared);
        var (_, reopened) = Services(fixture, agent, runtime);
        var result = await reopened.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.Tasks.Count).IsEqualTo(2);
        var old = result.Tasks.Single(item => item.Task.Id == original.TaskIds.Single());
        await Assert.That(old.Task.Current.Sources.Single().Source).IsEqualTo(source.Reference);
        await Assert.That(old.CanQueue).IsTrue();
        await Assert.That(() => reopened.PrepareAsync(project, [changed.Reference,], false, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(agent.RunCalls).IsEqualTo(2);
    }

    [Test]
    public async Task PlannedPathsCannotWidenExplicitScopeAsync()
    {
        string[] planned = ["README.md", "Extra.md",];
        var constrained = TaskWorkflowExecutionCoordinator.ResolveTargetFiles(["README.md",], planned);
        await Assert.That(constrained.Single()).IsEqualTo("README.md");
        await Assert.That(TaskWorkflowExecutionCoordinator.ResolveTargetFiles([], planned)).IsEquivalentTo(planned);
    }

    [Test]
    public async Task AutoPreparesSevenIssuesTogetherAndQueuesSharedTasksAsync()
    {
        using var fixture = new WorkspaceFixture();
        var template = fixture.Issues.Single();
        fixture.Issues = Enumerable.Range(1, 7).Select(number => template with
        {
            Id = 90 + number,
            Number = number,
            Url = new($"https://github.com/owner/repo/issues/{number}"),
            Title = $"Related change {number}",
        }).ToArray();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var observation = fixture.Service.State.Projects.Single();
        var selected = observation.Issues.Issues.Select(item => item.Reference).ToArray();
        var agent = CreateRuntime(groupByRequirement: true);
        using var runtime = agent.CreateService();
        var executor = new RecordingExecutor();
        var (_, service) = Services(fixture, agent, runtime, executor);
        var completed = new TaskCompletionSource<PreparationQueueSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var snapshots = new List<PreparationQueueSnapshot>();
        service.PreparationQueueChanged += (_, args) =>
        {
            if (args.Snapshot.TotalCount > 0)
            {
                snapshots.Add(args.Snapshot);
                return;
            }

            completed.TrySetResult(args.Snapshot);
        };

        var id = service.EnqueuePreparation(fixture.Root, observation.Registration.ProjectStateId, project,
            observation.Registration.LastKnownFullName, selected, true, TaskPreparationGranularity.Auto);
        var final = await completed.Task.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        await Assert.That(snapshots.Count).IsGreaterThan(0);
        await Assert.That(snapshots.All(snapshot => snapshot.Items is [var entry,] && entry.RequestId == id
            && entry.Sources.SequenceEqual(selected))).IsTrue();
        await Assert.That(agent.RunCalls).IsEqualTo(1);
        var outcome = final.RecentOutcomes!.Single();
        await Assert.That(outcome.RequestId).IsEqualTo(id);
        await Assert.That(outcome.Diagnostic).IsNull();
        await Assert.That(outcome.Status).IsEqualTo(PreparationStatus.Prepared);
        await Assert.That(outcome.TaskCount).IsEqualTo(2);
        await Assert.That(outcome.SourceOutcomes!.Select(item => item.Source)).IsEquivalentTo(selected);
        var view = await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(view.Preparations.Single().Sources).IsEquivalentTo(selected);
        await Assert.That(view.Tasks.Count).IsEqualTo(2);
        await Assert.That(executor.Started).IsEquivalentTo(view.Tasks.Select(item => item.Task.Id));
        foreach (var row in view.Tasks)
        {
            await Assert.That(row.Task.LastControlAction).IsEqualTo(TaskControlAction.Start);
            await Assert.That(row.Task.DeliveryApprovalRequired).IsNotNull();
            await Assert.That(row.Task.QueueOrder).IsNotNull();
            await Assert.That(row.Task.Current.Sources.Select(source => source.Source)).IsEquivalentTo(selected);
        }
    }

    [Test]
    public async Task QueueIsolatesFailuresAcrossSeparateSelectionsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var first = fixture.Service.State.Projects.Single().Issues.Issues.Single().Reference;
        var second = first with { IssueId = first.IssueId + 1, };
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new List<TaskIssueSelection>();
        var stages = new List<PreparationStage>();
        var errors = new List<string?>();
        var coordinator = new TaskPreparationQueueCoordinator(TimeProvider.System, null,
            async (_, _, _, selection, _, _, progress, _, token) =>
            {
                calls.AddRange(selection);
                progress(PreparationStage.Generating);
                if (selection.Contains(first))
                {
                    await release.Task.WaitAsync(token).ConfigureAwait(false);
                    throw new InvalidDataException("Malformed response");
                }

                return [new(Guid.NewGuid(), selection, "main", false, PreparationStatus.Prepared, [], [1,], [], null, null),];
            }, (_, _, _, _, _, error) =>
            {
                errors.Add(error);
                return Task.CompletedTask;
            });
        coordinator.PreparationQueueChanged += (_, args) =>
        {
            stages.AddRange(args.Snapshot.Items.Select(item => item.Stage));
            if (args.Snapshot.TotalCount != 0)
            {
                return;
            }

            finished.TrySetResult();
        };
        var third = first with { IssueId = first.IssueId + 2, };
        coordinator.Enqueue(null, null, project, "test", [first, first, third,], false, TaskPreparationGranularity.OnePerIssue);
        var id = coordinator.Enqueue(null, null, project, "test", [second,], false, TaskPreparationGranularity.Auto);
        var bulk = new BulkIssueGroup(BulkOperation.IssuePrepareOnly, []);
        coordinator.Enqueue(null, null, project, "test", [first, second,], false, TaskPreparationGranularity.Auto, bulk);
        await Assert.That(bulk.Completion.Task.IsCompletedSuccessfully).IsTrue();
        await Assert.That(bulk.Skipped.Count).IsEqualTo(2);
        var duplicate = coordinator.Enqueue(null, null, project, "test", [second,], false, TaskPreparationGranularity.Auto);
        await Assert.That(() => coordinator.Enqueue(null, null, project, "test", [first, first with { IssueId = 700, },],
            false, TaskPreparationGranularity.MergeIntoOne)).Throws<InvalidOperationException>();
        release.SetResult();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await Assert.That(duplicate).IsEqualTo(id);
        await Assert.That(calls).IsEquivalentTo([first, third, second,]);
        await Assert.That(stages).Contains(PreparationStage.Waiting);
        await Assert.That(stages).Contains(PreparationStage.Generating);
        var outcomes = coordinator.PreparationQueue.RecentOutcomes!;
        await Assert.That(errors.Single()).IsEqualTo("Malformed response");
        await Assert.That(outcomes.Count).IsEqualTo(2);
        await Assert.That(outcomes[0].Status).IsEqualTo(PreparationStatus.Prepared);
        await Assert.That(outcomes[1].Diagnostic).IsEqualTo("Malformed response");
        await Assert.That(outcomes[1].Sources).IsEquivalentTo([first, third,]);
    }

    [Test]
    public async Task OwnerAnswersSurviveSourceActivityAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var observation = fixture.Service.State.Projects.Single();
        var stateId = observation.Registration.ProjectStateId;
        var source = observation.Issues.Issues.Single();
        var agent = CreateRuntime();
        using var runtime = agent.CreateService();
        var (_, tasks) = Services(fixture, agent, runtime);
        var prepared = await tasks.PrepareAsync(project, [source.Reference,], true, CancellationToken.None).ConfigureAwait(false);
        var id = prepared.TaskIds.Single();
        fixture.Issues = [source.Issue with { UpdatedAt = source.Issue.UpdatedAt.AddHours(1), },];
        fixture.TargetRevisionOverride = new('c', 40);
        await fixture.Service.RefreshAsync(project, CancellationToken.None).ConfigureAwait(false);
        agent.RunHook = (request, _) => Task.FromResult(agent.Result with
        {
            FinalResponse = request.Prompt.Contains("Owner answer: Both", StringComparison.Ordinal)
                ? """{"isComplete":true,"summary":"Confirmed","issues":[]}"""
                : """{"isComplete":false,"summary":"Scope","issues":[{"question":"Which editions?","affectedArea":"Scope"}]}""",
        });
        using var executor = new TaskWorkflowExecutionCoordinator(fixture.Service,
            new FileTaskRepository(Path.Combine(fixture.Root, "task-state")), agent.CreateWorkflow(runtime),
            new GitTaskWorktreeManager(), new DeterministicTaskVerificationRunner(), TimeProvider.System);
        var (_, reopened) = Services(fixture, agent, runtime, executor);
        await reopened.ReconcileAfterRestartAsync(project, CancellationToken.None).ConfigureAwait(false);
        await executor.WaitForIdleAsync(stateId, id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(executor.LastError).IsNull();
        var row = (await tasks.ReadLocalAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single();
        var current = row.Task.Current;
        await Assert.That(current.ConfirmationItems!.Single().Question).IsEqualTo("Which editions?");
        await Assert.That(row.CanQueue).IsFalse();
        var edit = new TaskDefinitionEdit(current.Title, current.Objective, current.Context, current.Scope, current.Constraints,
            current.AcceptanceCriteria, current.Deliverable, current.DeliveryMode, ConfirmationItems: current.ConfirmationItems,
            ConfirmationAnswers: ["Both",]);
        await tasks.EditDefinitionAsync(fixture.Root, stateId, project, id, current.Revision, edit, CancellationToken.None)
            .ConfigureAwait(false);
        var result = await tasks.ValidateTaskAsync(fixture.Root, stateId, project, id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.IsComplete).IsTrue();
        var after = (await tasks.ReadLocalAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single();
        await Assert.That(after.Task.Current.Sources.Single().Source).IsEqualTo(source.Reference);
        await Assert.That(after.Task.Current.ConfirmationItems ?? []).IsEmpty();
        await Assert.That(after.Task.LastControlAction).IsEqualTo(TaskControlAction.Pause);
        var proof = TaskWorkflowStateStore.LatestValidation(after.Task)!;
        await Assert.That(proof.CandidateRevision).IsEqualTo(fixture.TargetRevisionOverride);
        await Assert.That(proof.Evidence.Single().CandidateRevision).IsEqualTo(fixture.TargetRevisionOverride);
    }

    [Test]
    public async Task DispatchAcceptsOnlyTheAcknowledgedAssignmentToTheConnectedAccountAsync()
    {
        using var fixture = new WorkspaceFixture();
        fixture.Issues = [fixture.Issues.Single() with { Assignees = [], },];
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var observation = fixture.Service.State.Projects.Single();
        var source = observation.Issues.Issues.Single();
        var account = observation.Registration.ConnectionAccountId!.Value;
        var agent = CreateRuntime();
        using var runtime = agent.CreateService();
        var (_, tasks) = Services(fixture, agent, runtime);
        await tasks.PrepareAsync(project, [source.Reference,], true, CancellationToken.None).ConfigureAwait(false);
        var view = await tasks.ReadLocalAsync(project, CancellationToken.None).ConfigureAwait(false);
        var task = view.Tasks.Single().Task;
        var sibling = task with
        {
            Id = task.Id + 1,
            Delivery = new("feature", fixture.Checkout, TaskDeliveryMode.PullRequest,
                AssignedSourceIssueIds: [source.Issue.Number,]),
        };
        var preparation = view.Preparations.Single();
        var data = new TaskProjectData(TaskProjectData.CURRENT_SCHEMA_VERSION, Guid.NewGuid(), project, 1, [task, sibling,],
            [preparation with { TaskIds = [task.Id, sibling.Id,], },], view.Inventories, view.IssueSnapshots);
        var evidence = TaskDispatchSources.Create(task, data, observation.Registration);
        var assigned = source.Issue with { Assignees = [new(account, "owner"),], UpdatedAt = source.Issue.UpdatedAt.AddHours(1), };
        fixture.Issues = [assigned,];
        await fixture.Service.RefreshAsync(project, CancellationToken.None).ConfigureAwait(false);
        var current = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var context = await fixture.Service.CaptureTaskContextAsync(project, [source.Reference,], CancellationToken.None,
            dispatchTarget: observation.Registration.LastKnownDefaultBranch, dispatchSources: evidence).ConfigureAwait(false);
        await Assert.That(context.Sources.Single().Reference).IsEqualTo(source.Reference);
        var unrelated = TaskDispatchSources.Create(task, data with { Preparations = [preparation,], }, observation.Registration);
        await Assert.That(unrelated.Match(source.Reference, current)).IsNull();
        var original = source with { Issue = source.Issue with { Labels = [new(2, "work", "red"), new(1, "bug", "blue"),], }, };
        var reordered = current with { Issue = assigned with { Labels = original.Issue.Labels.Reverse().ToArray(), }, };
        await Assert.That((evidence with { Snapshots = [original,], }).Match(source.Reference, reordered)).IsNotNull();
        await Assert.That((evidence with { PreparedConnectionId = Guid.NewGuid(), }).Match(source.Reference, current)).IsNull();
        var other = observation.Registration with { ConnectionAccountId = account + 1, };
        await Assert.That((evidence with { Registration = other, }).Match(source.Reference, current)).IsNull();
        var extra = assigned with { Assignees = [.. assigned.Assignees, new(account + 1, "other"),], };
        await Assert.That(evidence.Match(source.Reference, current with { Issue = extra, })).IsNull();
        await Assert.That(evidence.Match(source.Reference, current with { Issue = assigned with { Body = "New scope", }, })).IsNull();
    }

    [Test]
    public async Task DispatchWithoutDiscussionProofRejectsTimestampChangeAtCommitAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var context = await fixture.Service.CaptureTaskContextAsync(project, [source.Reference,], CancellationToken.None,
            dispatchSources: new([source,], null, null, fixture.Service.State.Projects.Single().Registration))
            .ConfigureAwait(false);
        fixture.Issues = [source.Issue with { UpdatedAt = source.Issue.UpdatedAt.AddHours(1), },];
        fixture.IssueComments = [new(12, new(56, "reviewer"), "Change scope", DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch),];
        await Assert.That(() => fixture.Service.CommitTaskContextAsync(context, new Dictionary<string, string>(),
            static _ => Task.CompletedTask, CancellationToken.None, dispatch: true)).Throws<TaskSourceChangedException>();
    }

    [Test]
    [Arguments("timestamp")]
    [Arguments("discussion")]
    [Arguments("body")]
    [Arguments("author")]
    [Arguments("annotation")]
    public async Task DispatchRechecksContentAndDiscussionAfterTimestampChangeAsync(string change)
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var observation = fixture.Service.State.Projects.Single();
        var source = observation.Issues.Issues.Single();
        var agent = CreateRuntime();
        using var runtime = agent.CreateService();
        var (issues, tasks) = Services(fixture, agent, runtime);
        var prepared = await tasks.PrepareAsync(project, [source.Reference,], true, CancellationToken.None).ConfigureAwait(false);
        var id = prepared.TaskIds.Single();
        var original = await tasks.ReadLocalAsync(project, CancellationToken.None).ConfigureAwait(false);
        var reference = original.Tasks.Single().Task.Current.Sources.Single().Definition!;
        if (change == "annotation")
        {
            await issues.SaveAnnotationAsync(project, reference.IssueId, 0, "Require another test.", CancellationToken.None)
                .ConfigureAwait(false);
        }

        fixture.Issues = [source.Issue with
        {
            UpdatedAt = source.Issue.UpdatedAt.AddHours(1),
            Body = change == "body" ? "Changed requirements" : source.Issue.Body,
            Author = change == "author" ? new(856, "different") : source.Issue.Author,
        },];
        if (change == "discussion")
        {
            fixture.IssueComments = [new(12, new(56, "reviewer"), "Change scope", DateTimeOffset.UnixEpoch,
                DateTimeOffset.UnixEpoch),];
        }

        await fixture.Service.RefreshAsync(project, CancellationToken.None).ConfigureAwait(false);
        var preview = await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        if (change == "timestamp")
        {
            await Assert.That(preview.Tasks.Single().Blocker).IsNull();
        }

        await Assert.That(preview.Tasks.Single().Status).IsEqualTo(change == "timestamp"
            ? PreparedTaskStatus.Ready : PreparedTaskStatus.Blocked);
        using var executor = new TaskWorkflowExecutionCoordinator(fixture.Service,
            new FileTaskRepository(Path.Combine(fixture.Root, "task-state")), agent.CreateWorkflow(runtime),
            new GitTaskWorktreeManager(), new DeterministicTaskVerificationRunner(), TimeProvider.System);
        var (_, reopened) = Services(fixture, agent, runtime, executor);
        await reopened.ReconcileAfterRestartAsync(project, CancellationToken.None).ConfigureAwait(false);
        await executor.WaitForIdleAsync(observation.Registration.ProjectStateId, id, CancellationToken.None).ConfigureAwait(false);
        var result = await reopened.ReadLocalAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.IssueSnapshots.Single().Issue.UpdatedAt).IsEqualTo(source.Issue.UpdatedAt);
        var row = result.Tasks.Single();
        await Assert.That(row.Task.Current.Sources.Single().Definition!.Digest).IsEqualTo(reference.Digest);
        await Assert.That(row.Task.Current.Sources.Single().Source).IsEqualTo(source.Reference);
        var validation = row.Task.WorkflowRevisions![0].Stages.First(stage => stage.Kind == TaskWorkflowStageKind.Validation);
        await Assert.That(validation.Attempts[^1].State).IsEqualTo(change == "timestamp"
            ? TaskWorkflowAttemptState.Passed : TaskWorkflowAttemptState.NeedsInput);
    }

    [Test]
    public async Task QueuedTaskBecomesBlockedWhenOnlySourceDiscussionChangesAsync()
    {
        using var fixture = new WorkspaceFixture();
        fixture.IssueComments = [new(12, new(56, "reviewer"), "Initial discussion", DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch),];
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var selected = fixture.Service.State.Projects.Single().Issues.Issues.Single().Reference;
        var runtimeFixture = CreateRuntime();
        using var runtime = runtimeFixture.CreateService();
        var (_, tasks) = Services(fixture, runtimeFixture, runtime);
        var result = await tasks.PrepareAsync(project, [selected,], true, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(PreparationStatus.Prepared);
        var before = await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(before.Tasks.Single().Status).IsEqualTo(PreparedTaskStatus.Ready);

        fixture.IssueComments = [fixture.IssueComments[0] with
        {
            Body = "Changed discussion", UpdatedAt = DateTimeOffset.UnixEpoch.AddMinutes(1),
        },];
        var after = await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(after.Tasks.Single().Status).IsEqualTo(PreparedTaskStatus.Blocked);
        await Assert.That(after.Tasks.Single().Blocker).IsNotNull();
    }

    /// <summary>Verifies annotation revision history, frozen preparation provenance and stale coverage rejection.</summary>
    [Test]
    public async Task AnnotatedPreparationRetainsHistoryAndBlocksEditedCoverageAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = CreateRuntime();
        using var runtime = runtimeFixture.CreateService();
        var (issues, tasks) = Services(fixture, runtimeFixture, runtime);
        var original = (await issues.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Single();
        var annotated = await issues.SaveAnnotationAsync(project, original.Id, 0, "Retain the public API.", CancellationToken.None)
            .ConfigureAwait(false);
        var annotation = annotated.CurrentAnnotation!;
        await Assert.That(annotation.Revision).IsEqualTo(1);
        var duplicate = await issues.SaveAnnotationAsync(project, original.Id, 0, annotation.Markdown, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(duplicate.AnnotationHistory!.Count).IsEqualTo(1);

        var comment = new IssueAnnotationComment(Guid.NewGuid(), source.Revision, source.Issue.Body!, "Clarify this paragraph.");
        var secondComment = new IssueAnnotationComment(Guid.NewGuid(), source.Revision, "Description", "Add a verification step.");
        await Assert.That(() => issues.SaveAnnotationAsync(project, original.Id, 1, annotation.Markdown, CancellationToken.None,
            [comment with { SourceRevision = "unknown", },])).Throws<ArgumentException>();
        var anchored = await issues.SaveAnnotationAsync(project, original.Id, 1, annotation.Markdown, CancellationToken.None,
            [comment, secondComment,])
            .ConfigureAwait(false);
        annotation = anchored.CurrentAnnotation!;
        await Assert.That(annotation.Revision).IsEqualTo(2);
        var savedComments = annotation.Comments!;
        await Assert.That(savedComments.Count).IsEqualTo(2);
        await Assert.That(savedComments[0]).IsEqualTo(comment);
        await Assert.That(savedComments[1]).IsEqualTo(secondComment);
        await Assert.That(annotation.DisplayMarkdown).Contains(comment.Quote);
        await Assert.That(annotation.DisplayMarkdown).Contains(comment.Markdown);
        var duplicateComments = await issues.SaveAnnotationAsync(project, original.Id, 1, annotation.Markdown, CancellationToken.None,
            [comment with { }, secondComment with { },]).ConfigureAwait(false);
        await Assert.That(duplicateComments.AnnotationHistory!.Count).IsEqualTo(2);

        var result = await tasks.PrepareAsync(project, [source.Reference,], false, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(PreparationStatus.Prepared);
        var prepared = (await issues.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Single();
        var definition = prepared.Current!;
        await Assert.That(definition.Provenance.Annotation).IsEqualTo(annotation);
        var captured = result.InputAttempts!.Single();
        await Assert.That(captured.Sources.Single().Annotation).IsEqualTo(annotation);
        await Assert.That(captured.Definitions!.Single()).IsEqualTo(IssueDefinitionPlanning.Reference(definition));
        var digest = IssueDefinitionAnalysis.Digest(definition);
        var task = (await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single();
        await Assert.That(task.CanQueue).IsTrue();

        using var coordinator = new TaskWorkflowExecutionCoordinator(fixture.Service,
            new FileTaskRepository(Path.Combine(fixture.Root, "task-state")), runtimeFixture.CreateWorkflow(runtime),
            new GitTaskWorktreeManager(), new DeterministicTaskVerificationRunner(), TimeProvider.System);
        var (reopenedIssues, reopenedTasks) = Services(fixture, runtimeFixture, runtime, coordinator);
        var cleared = await reopenedIssues.SaveAnnotationAsync(project, original.Id, 2, "", CancellationToken.None, [])
            .ConfigureAwait(false);
        await Assert.That(cleared.CurrentAnnotation!.Revision).IsEqualTo(3);
        await Assert.That(cleared.CurrentAnnotation.Comments).IsNull();
        await Assert.That(cleared.AnnotationHistory![1]).IsEqualTo(annotation);
        await Assert.That(cleared.AnnotationHistory[0].Comments).IsNull();
        await Assert.That(cleared.IsStale).IsTrue();
        await Assert.That(IssueDefinitionAnalysis.Digest(cleared.Current!)).IsEqualTo(digest);
        await Assert.That(() => reopenedIssues.SaveAnnotationAsync(project, original.Id, 1, "Stale editor", CancellationToken.None))
            .Throws<InvalidOperationException>();

        await Assert.That((await reopenedTasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single().CanQueue)
            .IsTrue();
        await reopenedTasks.QueueAsync(project, task.Task.Id, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(fixture.Service.State.Projects.Single().Registration.ProjectStateId, task.Task.Id,
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => reopenedTasks.PrepareAsync(project, [source.Reference,], true, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(result.InputAttempts!.Single().Sources.Single().Annotation).IsEqualTo(annotation);
        var retained = (await reopenedTasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single();
        await Assert.That(retained.Task.Id).IsEqualTo(task.Task.Id);
        await Assert.That(retained.Task.Current.Sources.Single().Definition).IsEqualTo(IssueDefinitionPlanning.Reference(definition));
        await Assert.That(retained.Task.QueueOrder).IsNotNull();
        await Assert.That(Desktop.Services.TaskStatusPresentation.Resolve(retained)).IsEqualTo(TaskDisplayStatus.NeedsInput);
    }

    /// <summary>Verifies Task controls preserve identity, queue order and historical source coverage after cancellation.</summary>
    [Test]
    public async Task StartPauseResumeAndCancelPreserveTaskHistoryAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var selection = fixture.Service.State.Projects.Single().Issues.Issues.Single().Reference;
        var runtimeFixture = CreateRuntime();
        using var runtime = runtimeFixture.CreateService();
        var (_, tasks) = Services(fixture, runtimeFixture, runtime);
        var prepared = await tasks.PrepareAsync(project, [selection,], false, CancellationToken.None).ConfigureAwait(false);
        var id = prepared.TaskIds.Single();
        await tasks.ControlAsync(project, id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        var started = (await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single();
        await Assert.That(started.Status).IsEqualTo(PreparedTaskStatus.Ready);
        await tasks.ControlAsync(project, id, TaskControlAction.Pause, CancellationToken.None).ConfigureAwait(false);
        var paused = (await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single();
        await Assert.That(paused.Status).IsEqualTo(PreparedTaskStatus.Paused);
        await Assert.That(paused.CanQueue).IsTrue();
        await tasks.ControlAsync(project, id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        var resumed = (await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single();
        await Assert.That(resumed.Status).IsEqualTo(PreparedTaskStatus.Ready);
        await Assert.That(resumed.Task.QueueOrder).IsEqualTo(started.Task.QueueOrder);
        await tasks.ControlAsync(project, id, TaskControlAction.Cancel, CancellationToken.None).ConfigureAwait(false);
        var (_, reopened) = Services(fixture, runtimeFixture, runtime);
        var cancelled = (await reopened.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single();
        await Assert.That(cancelled.Status).IsEqualTo(PreparedTaskStatus.Cancelled);
        await Assert.That(cancelled.Task.Reference).IsEqualTo(started.Task.Reference);
        await Assert.That(cancelled.Task.ControlHistory!.Select(item => item.Action)).IsEquivalentTo(
            new[] { TaskControlAction.Start, TaskControlAction.Pause, TaskControlAction.Start, TaskControlAction.Cancel, });
        await Assert.That(cancelled.Task.Current.Sources.Single().Definition).IsEqualTo(started.Task.Current.Sources.Single().Definition);
        await Assert.That(async () => await reopened.QueueAsync(project, id, CancellationToken.None).ConfigureAwait(false))
            .Throws<InvalidOperationException>();
        var retry = await reopened.PrepareAsync(project, [selection,], true, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(retry.Status).IsEqualTo(PreparationStatus.Prepared);
        await Assert.That(retry.Id).IsNotEqualTo(prepared.Id);
        var replacementId = retry.TaskIds.Single();
        await Assert.That(replacementId).IsGreaterThan(id);
        var (_, reloaded) = Services(fixture, runtimeFixture, runtime);
        var history = await reloaded.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(history.Tasks.Single(item => item.Task.Id == id).Status).IsEqualTo(PreparedTaskStatus.Cancelled);
        await Assert.That(history.Tasks.Single(item => item.Task.Id == replacementId).Task.LastControlAction)
            .IsEqualTo(TaskControlAction.Start);
        await Assert.That(history.Preparations.Single(item => item.Id == prepared.Id).TaskIds.Single()).IsEqualTo(id);
        await Assert.That(() => reloaded.PrepareAsync(project, [selection,], false, CancellationToken.None))
            .Throws<InvalidOperationException>();
    }

    /// <summary>Verifies that a Task owns revision-bound workflow stages and nested implementation slices.</summary>
    [Test]
    public async Task WorkflowRevisionsRoundTripWithoutRewritingEvidenceAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var selection = fixture.Service.State.Projects.Single().Issues.Issues.Single().Reference;
        var runtimeFixture = CreateRuntime();
        using var runtime = runtimeFixture.CreateService();
        var (_, tasks) = Services(fixture, runtimeFixture, runtime);
        await tasks.PrepareAsync(project, [selection,], false, CancellationToken.None).ConfigureAwait(false);
        var task = (await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single().Task;
        var criteria = task.Current.AcceptanceCriteria.Select(item => item.Id).ToArray();
        var evidence = new TaskWorkflowEvidence(TaskWorkflowEvidenceKind.Verified, "Acceptance passed", "verification.json", "candidate");
        var attempt = new TaskWorkflowAttempt(1, TaskWorkflowAttemptState.Passed, TaskWorkflowActor.Harness, DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch.AddSeconds(1), "candidate", "Passed", [evidence,]);
        var revision = new TaskWorkflowRevision(1, task.Current.Revision, [],
            [new(1, "Implement result", "Meet acceptance criteria", criteria,
                [new(1, "Verify result", TaskWorkflowStageKind.Verification, [attempt,]),], TargetFiles: ["src/Value.cs",]),]);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            await claim.CommitAsync(claim.Data with { Tasks = [task with { WorkflowRevisions = [revision,], },], }, CancellationToken.None)
                .ConfigureAwait(false);
            await Assert.That(() => claim.CommitAsync(claim.Data with
            {
                Tasks = [task with { WorkflowRevisions = [revision with { Slices = [], },], },],
            }, CancellationToken.None)).Throws<InvalidOperationException>();
        }

        var reopened = (await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single().Task;
        await Assert.That(reopened.Reference).IsEqualTo(task.Reference);
        var workflow = reopened.WorkflowRevisions!.Single();
        await Assert.That(workflow.Slices.Single().TargetFiles!.Single()).IsEqualTo("src/Value.cs");
        await Assert.That(workflow.DefinitionRevision).IsEqualTo(task.Current.Revision);
        await Assert.That(workflow.Slices.Single().Stages.Single().Attempts.Single().Evidence.Single()).IsEqualTo(evidence);
    }

    [Test]
    public async Task RejectsBriefReferencingUnknownRequirementsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = CreateRuntime(tamper: true);
        using var runtime = runtimeFixture.CreateService();
        var (issues, tasks) = Services(fixture, runtimeFixture, runtime);
        var result = await tasks.PrepareAsync(project, [source.Reference,], true, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(PreparationStatus.Failed);
        await Assert.That(result.Diagnostic).IsNotNull();
        var view = await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(view.Tasks.Count).IsEqualTo(0);
        var managed = (await issues.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Single();
        await Assert.That(managed.Current!.Requirements[0].Text).IsEqualTo("Implement the requested result.");
        await Assert.That(managed.Definitions.Count).IsEqualTo(1);
    }

    [Test]
    public async Task MergedBriefSharesMatchingAcceptanceAcrossBothIssuesAsync()
    {
        using var fixture = new WorkspaceFixture();
        fixture.Issues = [fixture.Issues[0], fixture.Issues[0] with
        {
            Id = 92,
            Number = 2,
            Title = "Related work",
            Url = new("https://github.com/owner/repo/issues/2"),
        },];
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var selected = fixture.Service.State.Projects.Single().Issues.Issues.Select(item => item.Reference).ToArray();
        var agent = CreateRuntime();
        using var runtime = agent.CreateService();
        var (_, tasks) = Services(fixture, agent, runtime);
        var results = await tasks.PrepareGroupedAsync(project, selected, false, TaskPreparationGranularity.MergeIntoOne,
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(results.Single().Status).IsEqualTo(PreparationStatus.Prepared);
        var view = await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        var task = view.Tasks.Single().Task.Current;
        await Assert.That(task.Sources.Count).IsEqualTo(2);
        await Assert.That(task.AcceptanceCriteria.Count).IsEqualTo(2);
        await Assert.That(task.Sources[0].Coverage[0].CriterionIds).IsEquivalentTo(task.Sources[1].Coverage[0].CriterionIds);
    }

    [Test]
    public async Task AdmitsIndependentIssueWhileAnotherDefinitionNeedsInputAsync()
    {
        using var fixture = new WorkspaceFixture();
        fixture.Issues = [fixture.Issues[0], fixture.Issues[0] with
        {
            Id = 92,
            Number = 2,
            Title = "Independent work",
            Body = "An independent result.",
            Url = new("https://github.com/owner/repo/issues/2"),
        },];
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var selected = fixture.Service.State.Projects.Single().Issues.Issues.Select(item => item.Reference).ToArray();
        var runtimeFixture = CreateRuntime(unresolvedIssue: 91, noIdentifiedRequirements: true);
        using var runtime = runtimeFixture.CreateService();
        var (issues, tasks) = Services(fixture, runtimeFixture, runtime);
        var result = await tasks.PrepareAsync(project, selected, true, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(PreparationStatus.NeedsInput);
        await Assert.That(result.Questions.Single().IssueId).IsEqualTo(91);
        var pending = PreparationSourceOutcome.From(result, selected.Single(item => item.IssueId == 91));
        var completed = PreparationSourceOutcome.From(result, selected.Single(item => item.IssueId == 92));
        await Assert.That(pending.Status).IsEqualTo(PreparationStatus.NeedsInput);
        await Assert.That(pending.Diagnostic).IsEqualTo(result.Questions.Single().Question);
        await Assert.That(completed.Status).IsEqualTo(PreparationStatus.Prepared);
        await Assert.That(completed.Diagnostic).IsNull();
        var managed = await issues.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        var blocked = managed.Single(item => item.Source.Issue.Id == 91);
        var ready = managed.Single(item => item.Source.Issue.Id == 92);
        await Assert.That(blocked.AnalysisState).IsEqualTo(ManagedIssueAnalysisState.NeedsInput);
        await Assert.That(ready.AnalysisState).IsEqualTo(ManagedIssueAnalysisState.Ready);
        var view = await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        var task = view.Tasks.Single().Task;
        await Assert.That(task.Id).IsEqualTo(1);
        await Assert.That(task.Current.Sources.Single().Source.IssueId).IsEqualTo(92);
        await Assert.That(task.Current.Sources.Single().Definition).IsEqualTo(IssueDefinitionPlanning.Reference(ready.Current!));
        await Assert.That(task.QueueOrder).IsNotNull();
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(1);
    }

    [Test]
    public async Task AdmitsIdentifiedRequirementsInAnIssueWithOtherOpenQuestionsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var selected = fixture.Service.State.Projects.Single().Issues.Issues.Single().Reference;
        var runtimeFixture = CreateRuntime(unresolvedIssue: selected.IssueId);
        using var runtime = runtimeFixture.CreateService();
        var (_, tasks) = Services(fixture, runtimeFixture, runtime);
        var result = await tasks.PrepareAsync(project, [selected,], true, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(PreparationStatus.NeedsInput);
        await Assert.That(result.Questions.Single().IssueId).IsEqualTo(selected.IssueId);
        var view = await tasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        var admitted = view.Tasks.Single();
        await Assert.That(admitted.Task.Reference).IsEqualTo("&1");
        await Assert.That(admitted.Status).IsEqualTo(PreparedTaskStatus.Ready);
        await Assert.That(admitted.Task.Current.Sources.Single().Coverage.Count).IsEqualTo(2);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task TrackingOnlySourcesNeedNoOwnerReplyAndPreserveIndependentWorkAsync(bool mixed)
    {
        using var fixture = new WorkspaceFixture();
        if (mixed)
        {
            fixture.Issues = [fixture.Issues[0], fixture.Issues[0] with
            {
                Id = 92, Number = 2, Title = "Independent work", Url = new("https://github.com/owner/repo/issues/2"),
            },];
        }

        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var sources = fixture.Service.State.Projects.Single().Issues.Issues.Select(item => item.Reference).ToArray();
        var agent = CreateRuntime(trackingOnly: 91);
        using var runtime = agent.CreateService();
        var (issues, tasks) = Services(fixture, agent, runtime);
        var result = await tasks.PrepareAsync(project, sources, true, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(mixed ? PreparationStatus.Prepared : PreparationStatus.NoAction);
        await Assert.That(result.Questions).IsEmpty();
        var tracking = sources.Single(item => item.IssueId == 91);
        await Assert.That(PreparationSourceOutcome.From(result, tracking).Status).IsEqualTo(PreparationStatus.NoAction);
        var managed = (await issues.ReadAsync(project, CancellationToken.None).ConfigureAwait(false))
            .Single(item => item.Source.Reference == tracking);
        await Assert.That(managed.AnalysisState).IsEqualTo(ManagedIssueAnalysisState.Ready);
        await Assert.That(managed.Current!.NoTaskReason).IsEqualTo("Progress tracker.");
        var (_, reopened) = Services(fixture, agent, runtime);
        var view = await reopened.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(view.Tasks.Count).IsEqualTo(mixed ? 1 : 0);
        await Assert.That(view.Tasks.SelectMany(item => item.Task.Current.Sources).Any(item => item.Source == tracking)).IsFalse();
    }

    private static RuntimeFixture CreateRuntime(bool tamper = false, long? unresolvedIssue = null,
        bool noIdentifiedRequirements = false, bool groupByRequirement = false, long? trackingOnly = null)
    {
        var runtime = new RuntimeFixture();
        runtime.RunHook = (request, _) =>
        {
            if (request.Prompt.Contains("Authorized batch input (JSON):", StringComparison.Ordinal))
            {
                var batch = JsonSerializer.Deserialize(Section(request.Prompt, "Authorized batch input (JSON):"),
                    PlannerJsonContext.Default.BatchPlannerInput)!;
                var drafts = batch.PendingDefinitions.Select(item => new BatchDefinitionDraft(item.Source.Reference,
                    Draft(item.Source, batch.Planning.DefaultTarget, unresolvedIssue, noIdentifiedRequirements))).ToArray();
                drafts = drafts.Select(item => item.Source.IssueId != trackingOnly ? item : item with
                {
                    Definition = item.Definition with { Requirements = [], AcceptanceCriteria = [], NoTaskReason = "Progress tracker.", },
                }).ToArray();
                var provisional = drafts.Select(item => new IssueDefinition(checked((int)item.Source.IssueId), 1, item.Source,
                    item.Definition.Title, item.Definition.Objective, item.Definition.Background, item.Definition.Scope,
                    item.Definition.Constraints, item.Definition.Requirements, item.Definition.AcceptanceCriteria,
                    item.Definition.OpenQuestions, new(DateTimeOffset.UtcNow, batch.Planning.DefaultTarget, null, null, null, null,
                        null, null, [], true)));
                var definitions = (batch.Planning.IssueDefinitions ?? []).Concat(provisional)
                    .Where(item => batch.PlanningSources.Contains(item.Source) && item.Requirements.Count > 0).ToArray();
                var briefs = definitions.Select(item => new BatchPlannerProposal.Brief(
                    $"delivery-{item.IssueId}", "development", item.Title, item.Objective,
                    item.Requirements.Select(requirement => new BatchPlannerProposal.Requirement(item.Source.IssueId,
                        tamper ? "unknown" : requirement.Id)).ToArray(), [])).ToList();
                if (groupByRequirement)
                {
                    briefs = briefs.SelectMany(item => item.Requirements).GroupBy(item => item.RequirementKey)
                        .Select(group => new BatchPlannerProposal.Brief(group.Key, "development", $"Shared {group.Key}",
                            $"Deliver {group.Key} across the selection.", group.ToArray(), [])).ToList();
                }

                if (request.Prompt.Contains("Granularity mode: MERGE_INTO_ONE", StringComparison.Ordinal))
                {
                    var combined = briefs[0] with { Requirements = briefs.SelectMany(item => item.Requirements).ToArray(), };
                    briefs.Clear();
                    briefs.Add(combined);
                }

                return Task.FromResult(runtime.Result with
                {
                    FinalResponse = JsonSerializer.Serialize(new BatchPlannerProposal(drafts, briefs, [], "Independent deliverables."),
                        PlannerJsonContext.Default.BatchPlannerProposal),
                });
            }

            if (request.Prompt.Contains("Native Issue snapshot:", StringComparison.Ordinal))
            {
                var source = JsonSerializer.Deserialize(Section(request.Prompt, "Native Issue snapshot:", "Previous Issue Definition:"),
                    IssueDefinitionJsonContext.Default.ObservedIssue)!;
                var draft = Draft(source, "main", unresolvedIssue, noIdentifiedRequirements);

                return Task.FromResult(runtime.Result with
                {
                    ToolCalls = [],
                    FinalResponse = JsonSerializer.Serialize(draft, IssueDefinitionJsonContext.Default.IssueDefinitionDraft),
                });
            }

            var input = JsonSerializer.Deserialize(Section(request.Prompt, "Authorized planning input (JSON):"),
                PlannerJsonContext.Default.PlannerInput)!;
            var proposal = Proposal(input, tamper);
            return Task.FromResult(runtime.Result with
            {
                FinalResponse = JsonSerializer.Serialize(proposal, PlannerJsonContext.Default.PlannerProposal),
            });
        };
        return runtime;
    }

    private static IssueDefinitionDraft Draft(ObservedIssue source, string branch, long? unresolvedIssue, bool noIdentifiedRequirements)
    {
        if (source.Issue.Title is "Show annotation highlights" or "Automatically save annotations"
            or "Show the target branch in Task definitions")
        {
            return SampleDraft(source, branch);
        }

        var draft = new IssueDefinitionDraft(source.Issue.Title, "Implement the requested result.", "Repository context.",
            ["Current implementation",], ["Use TDD",],
            [new("outcome", "Implement the requested result.", branch),
                new("frame", "Preserve existing behavior.", branch, TaskCriterionKind.Frame),],
            [new("c1", "outcome", "The requested result is observable.", "Run the focused test", TaskCriterionKind.Outcome),
                new("c2", "frame", "Existing behavior remains intact.", "Run regression tests", TaskCriterionKind.Frame),],
            unresolvedIssue == source.Issue.Id ? ["Which result is expected?",] : []);
        return noIdentifiedRequirements && unresolvedIssue == source.Issue.Id ? draft with { Requirements = [], AcceptanceCriteria = [], }
            : draft;
    }

    private static IssueDefinitionDraft SampleDraft(ObservedIssue source, string branch)
    {
        var (objective, scope, outcome, proof) = source.Issue.Title switch
        {
            "Show annotation highlights" => ("Make annotated passages visible and navigable in the original document.",
                "Render persistent passage highlights and navigate to the corresponding annotation card.",
                "A saved annotation is highlighted after reopening the Issue and clicking it selects its card.",
                "Open the same Issue twice and verify the highlighted quotation and corresponding card."),
            "Automatically save annotations" => ("Persist annotation edits and deletions automatically.",
                "Debounced local annotation persistence and safe completion before leaving the Issue.",
                "Edited and removed annotations persist across reopening without a Save button.",
                "Edit a comment, navigate away, reopen the Issue, remove it, then verify the saved list is empty."),
            _ => ("Expose the Task's verified target branch in its detail page.",
                "Display the verified branch and planning revision alongside the Task Definition.",
                "A Task prepared for release displays the release branch and its verified commit.",
                "Prepare against release and inspect the Task Definition target fields."),
        };
        return new(source.Issue.Title, objective, source.Issue.Body ?? "", [scope,],
            ["Follow the repository's development and verification conventions.", "Retain the existing Task data and source linkage.",],
            [new("outcome", objective, branch),
                new("frame", "Preserve existing Issue and Task identities and history.", branch, TaskCriterionKind.Frame),],
            [new("verify-outcome", "outcome", outcome, proof, TaskCriterionKind.Outcome),
                new("verify-frame", "frame", "Existing persisted records can still be opened and inspected.",
                    "Open existing stored Issues and Tasks and verify their references and history.", TaskCriterionKind.Frame),], []);
    }

    private static PlannerProposal Proposal(PlannerInput input, bool tamper)
    {
        var definitions = input.IssueDefinitions ?? throw new InvalidOperationException("Planner input has no Issue Definition.");
        var inventories = definitions.Select(definition =>
        {
            var exact = input.ExistingInventories.Single(item => item.Source == definition.Source);
            if (!IssueDefinitionPlanning.SameRequirements(exact, definition))
            {
                throw new InvalidOperationException("Planner input substituted the analyzed requirements.");
            }

            var requirements = tamper
                ? definition.Requirements.Select((item, index) => index == 0 ? item with { Text = "Rewritten by Planner.", } : item)
                    .ToArray()
                : definition.Requirements;
            return new PlannerProposal.Inventory(definition.Source.IssueId, definition.Source.Revision, requirements);
        }).ToArray();
        var tasks = definitions.Select(definition => new PlannerProposal.Delivery(
            $"delivery-{definition.IssueId}", "development", definition.Title, definition.Objective, definition.Background,
            definition.Scope, definition.Constraints,
            definition.AcceptanceCriteria.Select(item => new PlannerProposal.Criterion(item.Id, item.Outcome, item.Proof, item.Kind))
                .ToArray(),
            input.DefaultTarget,
            definition.Requirements.Select(item => new PlannerProposal.Allocation(definition.Source.IssueId, definition.Source.Revision,
                item.Id, definition.AcceptanceCriteria.Where(criterion => criterion.RequirementId == item.Id)
                    .Select(criterion => criterion.Id).ToArray())).ToArray(), [], definition.Title switch
                    {
                        "Show annotation highlights" => "Updated document highlights and card navigation with desktop regression evidence.",
                        "Automatically save annotations" => "Local automatic persistence and deletion with reopen and saved-state tests.",
                        "Show the target branch in Task definitions" => "Task Definition target display and focused branch verification.",
                        _ => "Verified change",
                    })).ToArray();
        return new(inventories, tasks, [], [], "Deliver verified outcomes independently.");
    }

    private static string Section(string prompt, string marker, string? after = null)
    {
        var start = prompt.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0)
        {
            throw new InvalidOperationException("The expected typed prompt section is missing.");
        }

        start += marker.Length;
        var end = after is null ? prompt.Length : prompt.IndexOf(after, start, StringComparison.Ordinal);
        return prompt[start..end].Trim();
    }

    private static (ManagedIssueService Issues, TaskPreparationService Tasks) Services(WorkspaceFixture fixture,
        RuntimeFixture runtimeFixture, RuntimeService runtime, ITaskWorkflowExecutor? executor = null)
    {
        var workflow = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var issues = new ManagedIssueService(fixture.Service, new FileManagedIssueRepository(), store, workflow, TimeProvider.System);
        return (issues, new TaskPreparationService(fixture.Service, store, workflow, TimeProvider.System, issues,
            workflowCoordinator: executor));
    }

    private sealed class RecordingExecutor(int expectedStarts = 1) : ITaskWorkflowExecutor
    {
        public TaskCompletionSource Dispatched { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task AcceptStart { get; init; } = Task.CompletedTask;

        public System.Collections.Concurrent.ConcurrentQueue<int> Started { get; } = [];

        public event EventHandler<TaskWorkflowChangedEventArgs>? WorkflowChanged;

        public void NotifyWorkflowChanged(in Guid projectStateId, RepositoryIdentity project, int taskId, string? stageTitle = null,
            string? message = null, TaskWorkflowChangeKind kind = TaskWorkflowChangeKind.StateChanged)
        {
            WorkflowChanged?.Invoke(this, new(projectStateId, project, taskId, stageTitle, message, kind));
        }

        public bool IsRunning(in Guid projectStateId, int taskId)
        {
            return AcceptStart.IsCompleted && Started.Contains(taskId);
        }

        public Task StartOrResumeAsync(string root, Guid projectStateId, RepositoryIdentity project, int taskId,
            TaskValidationHandler validateTask, CancellationToken cancellationToken)
        {
            Started.Enqueue(taskId);
            if (Started.Count == expectedStarts)
            {
                Dispatched.TrySetResult();
            }

            return AcceptStart;
        }

        public Task ReconcileOrphanedRunsAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
            CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task PauseAsync(Guid projectStateId, int taskId, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task CancelAsync(Guid projectStateId, RepositoryIdentity project, string checkout, int taskId, string? branchName,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task ReconcileOpenPullRequestsAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
            CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task WaitForIdleAsync(Guid projectStateId, int taskId, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }
}