// -----------------------------------------------------------------------
// <copyright file="CompleteAttemptAsyncTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Agents;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests.TaskWorkflowStateStoreTests;

internal sealed class CompleteAttemptAsyncTests
{
    /// <summary>Two independent writers may report the same result, but only one can advance the workflow.</summary>
    [Test]
    public async Task ConcurrentHarnessCompletionsCommitAndNotifyOnceAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var (task, workflow, stage) = await CreateVerificationAsync(fixture, project, projectId, agents).ConfigureAwait(false);
        var notifications = 0;
        TaskWorkflowStateStore OpenStore()
        {
            return new(new FileTaskRepository(), TimeProvider.System, agents,
                (_, _, _, _, _) => Interlocked.Increment(ref notifications));
        }

        var first = OpenStore();
        var handle = await first.BeginAttemptAsync(projectId, project, fixture.Checkout, task.Id, workflow, stage,
            TaskWorkflowActor.Harness, "abc", "Checking.", null, CancellationToken.None).ConfigureAwait(false);
        var before = await new FileTaskRepository().ReadAsync(projectId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        var persisted = before.Tasks.Single().WorkflowRevisions!.Single().Stages.Single().Attempts.Single();
        await Assert.That(persisted.AttemptId).IsNotNull();
        await Assert.That(persisted.AttemptId).IsEqualTo(handle.Started.AttemptId);
        await Assert.That(persisted.RunId).IsNull();

        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<PreparedTask?> CompleteAsync(TaskWorkflowStateStore writer)
        {
            await barrier.Task.ConfigureAwait(false);
            return await writer.CompleteAttemptAsync(handle, fixture.Checkout, TaskWorkflowAttemptState.Passed, "OK",
                [new(TaskWorkflowEvidenceKind.Verified, "OK", "report", "abc"),], null, "abc", CancellationToken.None)
                .ConfigureAwait(false);
        }

        var one = CompleteAsync(first);
        var two = CompleteAsync(OpenStore());
        barrier.SetResult();
        var results = await Task.WhenAll(one, two).ConfigureAwait(false);
        await Assert.That(results.Count(result => result is not null)).IsEqualTo(1);
        var accepted = results.Single(result => result is not null)!.WorkflowRevisions!.Single().Stages.Single().Attempts.Single();
        await Assert.That(await CompleteAsync(OpenStore()).ConfigureAwait(false)).IsNull();
        await Assert.That(() => first.CompleteAttemptAsync(handle, fixture.Checkout, TaskWorkflowAttemptState.Failed,
            "Late failure", [], null, "abc", CancellationToken.None)).Throws<WorkflowAttemptException>();
        await Assert.That(() => first.CompleteAttemptAsync(handle, fixture.Checkout, TaskWorkflowAttemptState.Passed, "OK",
            [new(TaskWorkflowEvidenceKind.Verified, "OK", "different", "abc"),], null, "abc", CancellationToken.None))
            .Throws<WorkflowAttemptException>();

        var after = await new FileTaskRepository().ReadAsync(projectId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        var saved = after.Tasks.Single().WorkflowRevisions!.Single().Stages.Single().Attempts.Single();
        await Assert.That(after.Revision).IsEqualTo(before.Revision + 1);
        await Assert.That(notifications).IsEqualTo(1);
        await Assert.That(saved.State).IsEqualTo(TaskWorkflowAttemptState.Passed);
        await Assert.That(saved.Evidence.Single().ArtifactReference).IsEqualTo("report");
        await Assert.That(saved.FinishedAt).IsEqualTo(accepted.FinishedAt);
    }

    /// <summary>A result for a prior definition cannot complete its stage after the owner edits the Task.</summary>
    [Test]
    public async Task SupersededDefinitionRejectsAttemptAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var (task, workflow, stage) = await CreateVerificationAsync(fixture, project, projectId, agents).ConfigureAwait(false);
        var repository = new FileTaskRepository();
        var tasks = new TaskPreparationService(fixture.Service, repository, agents, TimeProvider.System);
        var state = new TaskWorkflowStateStore(repository, TimeProvider.System, agents, (_, _, _, _, _) => { });
        var handle = await state.BeginAttemptAsync(projectId, project, fixture.Checkout, task.Id, workflow, stage,
            TaskWorkflowActor.Harness, "abc", "Verifying", null, CancellationToken.None).ConfigureAwait(false);
        await tasks.EditDefinitionAsync(fixture.Root, projectId, project, task.Id, task.Current.Revision,
            new TaskDefinitionEdit("Updated", "Updated objective", "Context", ["README.md",], [],
                task.Current.AcceptanceCriteria, "Guide"), CancellationToken.None).ConfigureAwait(false);

        var before = await repository.ReadAsync(projectId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => state.CompleteAttemptAsync(handle, fixture.Checkout, TaskWorkflowAttemptState.Passed,
            "Late", [], null, "abc", CancellationToken.None)).Throws<WorkflowAttemptException>();
        var after = await new FileTaskRepository().ReadAsync(projectId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(after.Tasks.Single().Current.Revision).IsEqualTo(2);
        await Assert.That(after.Revision).IsEqualTo(before.Revision);

        var next = await state.OpenNextWorkflowRevisionAsync(projectId, project, fixture.Checkout, task.Id, 2,
            TaskWorkflowProfile.Documentation, CancellationToken.None).ConfigureAwait(false);
        _ = await state.BeginAttemptAsync(projectId, project, fixture.Checkout, task.Id, next, next.Stages.Single(),
            TaskWorkflowActor.Agent, "def", "Planning", null, CancellationToken.None).ConfigureAwait(false);
        var restarted = new TaskWorkflowStateStore(new FileTaskRepository(), TimeProvider.System, agents, (_, _, _, _, _) => { });
        await restarted.ReconcileOrphanedProjectRunsAsync(projectId, project, fixture.Checkout, _ => false, CancellationToken.None)
            .ConfigureAwait(false);
        var recovered = await restarted.ReloadTaskAsync(projectId, project, fixture.Checkout, task.Id, CancellationToken.None)
            .ConfigureAwait(false);
        var history = recovered.WorkflowRevisions!;
        await Assert.That(history[0].Stages.Single().Attempts.Single().State).IsEqualTo(TaskWorkflowAttemptState.Running);
        await Assert.That(history[^1].Stages.Single().Attempts.Single().State).IsEqualTo(TaskWorkflowAttemptState.Interrupted);
    }

    /// <summary>A delayed verifier cannot replace the retry's candidate, evidence or timestamps.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task LateHarnessResultCannotSettleRetryAsync(bool passed)
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var (task, workflow, stage) = await CreateVerificationAsync(fixture, project, projectId, agents).ConfigureAwait(false);
        var verifier = new DelayedVerifier();
        var notifications = 0;
        var first = new TaskWorkflowStateStore(new FileTaskRepository(), TimeProvider.System, agents,
            (_, _, _, _, _) => Interlocked.Increment(ref notifications));
        var executor = new TaskWorkflowVerificationExecutor(verifier, first, (_, _, _, _, _) => { });
        var pending = executor.ExecuteAsync(projectId, project, fixture.Checkout, task.Id, workflow,
            new TaskVerificationRequest(projectId, fixture.Checkout, "base", "first", TaskWorkflowProfile.Documentation,
                [], null, null, false), CancellationToken.None);
        await verifier.Started.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        var restarted = new TaskWorkflowStateStore(new FileTaskRepository(), TimeProvider.System, agents, (_, _, _, _, _) => { });
        await restarted.ReconcileOrphanedProjectRunsAsync(projectId, project, fixture.Checkout, _ => false, CancellationToken.None)
            .ConfigureAwait(false);
        var retry = await restarted.BeginAttemptAsync(projectId, project, fixture.Checkout, task.Id, workflow, stage,
            TaskWorkflowActor.Harness, "retry", "Retry", null, CancellationToken.None).ConfigureAwait(false);

        verifier.Answer.SetResult(new(passed, "Late result", "late-report"));
        await Assert.That(() => pending).Throws<WorkflowAttemptException>();
        var after = await new FileTaskRepository().ReadAsync(projectId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        var attempts = after.Tasks.Single().WorkflowRevisions!.Single().Stages.Single().Attempts;
        await Assert.That(attempts[0].State).IsEqualTo(TaskWorkflowAttemptState.Interrupted);
        await Assert.That(attempts[0].AttemptId).IsNotNull();
        await Assert.That(attempts[0].AttemptId).IsNotEqualTo(retry.Started.AttemptId);
        await Assert.That(attempts[^1].AttemptId).IsEqualTo(retry.Started.AttemptId);
        await Assert.That(attempts[^1].State).IsEqualTo(TaskWorkflowAttemptState.Running);
        await Assert.That(attempts[^1].CandidateRevision).IsEqualTo("retry");
        await Assert.That(attempts[^1].StartedAt).IsEqualTo(retry.Started.StartedAt);
        await Assert.That(attempts[^1].FinishedAt).IsNull();
        await Assert.That(attempts[^1].Evidence).IsEmpty();
        await Assert.That(notifications).IsEqualTo(0);
    }

    private static async Task<(PreparedTask Task, TaskWorkflowRevision Workflow, TaskWorkflowStage Stage)> CreateVerificationAsync(
        WorkspaceFixture fixture, RepositoryIdentity project, Guid projectId, IAgentExecutionGateway agents)
    {
        var repository = new FileTaskRepository();
        var tasks = new TaskPreparationService(fixture.Service, repository, agents, TimeProvider.System);
        var task = await tasks.CreateManualTaskAsync(fixture.Root, projectId, project,
            new TaskCreateRequest("Documentation", "Test", "Exercise verification", "Context", ["README.md",], [],
                [new TaskCriterion("c1", "Docs", "Check", TaskCriterionKind.Outcome),], "main", "Guide"), CancellationToken.None)
            .ConfigureAwait(false);
        var stage = new TaskWorkflowStage(1, "Verify", TaskWorkflowStageKind.Verification, []);
        var workflow = new TaskWorkflowRevision(1, task.Current.Revision, [stage,], []);
        var claim = await repository.BeginUnitOfWorkAsync(projectId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            await TaskWorkflowStateStore.CommitTaskAsync(claim, task with { WorkflowRevisions = [workflow,], }, CancellationToken.None)
                .ConfigureAwait(false);
        }

        return (task, workflow, stage);
    }

    private sealed class DelayedVerifier : ITaskVerificationRunner
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<TaskVerificationOutcome> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<TaskVerificationOutcome> VerifyAsync(TaskVerificationRequest request, CancellationToken cancellationToken)
        {
            Started.SetResult();
            return Answer.Task.WaitAsync(cancellationToken);
        }
    }
}