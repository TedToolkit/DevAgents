// -----------------------------------------------------------------------
// <copyright file="AgentActivityServiceTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Activity;
using DevAgents.Application.Agents;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Tasks;
using DevAgents.Application.Workspaces;
using DevAgents.Infrastructure.Activity;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests;

internal sealed class AgentActivityServiceTests
{
    private static AgentActivityTarget SampleTarget()
    {
        return new(
            "C:/workspace",
            Guid.NewGuid(),
            new RepositoryIdentity(RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), 7),
            "TedToolkit/Geometry",
            ProjectObjectKind.Task,
            3,
            OpenChat: true);
    }

    [Test]
    public async Task PublishSupersedesPriorActionRequiredWithSameKeyAndResolvesOnCompleteAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-activity-svc-{Guid.NewGuid():N}");
        var path = Path.Combine(root, "activity.json");
        try
        {
            var clock = new RuntimeTestClock(new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero));
            using var service = new AgentActivityService(new AgentActivityStore(new AgentActivityStoreOptions(path)), clock);
            var target = SampleTarget();

            var raised = new List<AgentActivityStateChangedEventArgs>();
            service.Changed += (_, args) => raised.Add(args);

            var v1 = await service.PublishAsync(
                new AgentActivityMessage(
                    Guid.NewGuid(),
                    default,
                    AgentActivityRole.Architect,
                    AgentActivityEventKind.ProposalPendingApproval,
                    AgentActivityAttention.ActionRequired,
                    target,
                    ReplacementKey: "proposal:1",
                    SubjectTitle: "Draft v1"),
                CancellationToken.None).ConfigureAwait(false);

            clock.Advance(TimeSpan.FromMinutes(1));
            var v2 = await service.PublishAsync(
                new AgentActivityMessage(
                    Guid.NewGuid(),
                    default,
                    AgentActivityRole.Architect,
                    AgentActivityEventKind.ProposalPendingApproval,
                    AgentActivityAttention.ActionRequired,
                    target,
                    ReplacementKey: "proposal:1",
                    SubjectTitle: "Draft v2"),
                CancellationToken.None).ConfigureAwait(false);

            await Assert.That(service.State.Messages.Count).IsEqualTo(2);
            await Assert.That(service.State.Messages[0].Id).IsEqualTo(v2.Id);
            await Assert.That(service.State.Messages[0].Attention).IsEqualTo(AgentActivityAttention.ActionRequired);
            await Assert.That(service.State.Messages[1].Id).IsEqualTo(v1.Id);
            await Assert.That(service.State.Messages[1].Attention).IsEqualTo(AgentActivityAttention.Superseded);

            await service.ResolveByKeyAsync("proposal:1", AgentActivityAttention.Resolved, CancellationToken.None)
                .ConfigureAwait(false);
            await Assert.That(service.State.Messages[0].Attention).IsEqualTo(AgentActivityAttention.Resolved);
            await Assert.That(raised.Count).IsEqualTo(3);

            using var reopened = new AgentActivityService(new AgentActivityStore(new AgentActivityStoreOptions(path)), clock);
            await Assert.That(reopened.State.Messages.Count).IsEqualTo(2);
            await Assert.That(reopened.State.Messages[0].Attention).IsEqualTo(AgentActivityAttention.Resolved);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Test]
    public async Task ClearCompletedRemovesAllMessagesAndBoundedTrimRetainsActionRequiredAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-activity-bound-{Guid.NewGuid():N}");
        var path = Path.Combine(root, "activity.json");
        try
        {
            var clock = new RuntimeTestClock(new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero));
            using var service = new AgentActivityService(new AgentActivityStore(new AgentActivityStoreOptions(path)), clock);
            var target = SampleTarget();

            var urgent = await service.PublishAsync(
                new AgentActivityMessage(
                    Guid.NewGuid(),
                    default,
                    AgentActivityRole.Planner,
                    AgentActivityEventKind.TaskPreparationNeedsInput,
                    AgentActivityAttention.ActionRequired,
                    target,
                    ReplacementKey: "prep:urgent",
                    Count: 2),
                CancellationToken.None).ConfigureAwait(false);

            for (var i = 0; i < AgentActivityService.MAX_STORED_MESSAGES + 10; i++)
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                await service.PublishAsync(
                    new AgentActivityMessage(
                        Guid.NewGuid(),
                        default,
                        AgentActivityRole.Implementer,
                        AgentActivityEventKind.TaskStarted,
                        AgentActivityAttention.Informational,
                        target,
                        SubjectTitle: $"Task {i}"),
                    CancellationToken.None).ConfigureAwait(false);
            }

            await Assert.That(service.State.Messages.Count).IsEqualTo(AgentActivityService.MAX_STORED_MESSAGES);
            await Assert.That(service.State.Messages.Any(item => item.Id == urgent.Id)).IsTrue();

            await service.ReconcileActiveAttentionAsync("prep:", [], CancellationToken.None).ConfigureAwait(false);
            await Assert.That(service.State.Messages.Single(item => item.Id == urgent.Id).Attention)
                .IsEqualTo(AgentActivityAttention.Resolved);

            await service.PublishAsync(
                new AgentActivityMessage(
                    Guid.NewGuid(),
                    default,
                    AgentActivityRole.Planner,
                    AgentActivityEventKind.TaskPreparationNeedsConfirmation,
                    AgentActivityAttention.ActionRequired,
                    target,
                    ReplacementKey: "prep:confirm",
                    Count: 1),
                CancellationToken.None).ConfigureAwait(false);
            await service.ClearCompletedAsync(CancellationToken.None).ConfigureAwait(false);
            await Assert.That(service.State.Messages.Count).IsEqualTo(0);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Test]
    public async Task PreparationReportsTheQueueErrorAndTheClarificationInTheActivityFeedAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var observation = fixture.Service.State.Projects.Single();
        var stateId = observation.Registration.ProjectStateId;
        var source = observation.Issues.Issues.Single().Reference;
        var path = Path.Combine(fixture.Root, "activity.json");
        using var activity = new AgentActivityService(new AgentActivityStore(new AgentActivityStoreOptions(path)), TimeProvider.System);
        var publisher = new TaskActivityPublisher(fixture.Service, activity, TimeProvider.System);
        const string error = "The saved model is unavailable.";
        await publisher.PublishQueueExitAsync(fixture.Root, stateId, project, "repo", 1, error).ConfigureAwait(false);
        var failure = activity.State.Messages.Single();
        await Assert.That(failure.EventKind).IsEqualTo(AgentActivityEventKind.TaskPreparationFailed);
        await Assert.That(failure.Detail).IsEqualTo(error);
        await Assert.That(failure.Target.ProjectStateId).IsEqualTo(stateId);

        var request = new TaskPreparation(Guid.NewGuid(), [source,], "main", false, PreparationStatus.NeedsInput,
            [], [], [new(source.IssueId, "", "Which result?"),], null, null);
        await publisher.PublishPreparationActivityAsync(stateId, project, request, [], CancellationToken.None).ConfigureAwait(false);
        var question = activity.State.Messages.Single(item => item.EventKind == AgentActivityEventKind.TaskPreparationNeedsInput);
        await Assert.That(question.Detail).IsEqualTo("Which result?");
        await Assert.That(question.Target.PreparationId).IsEqualTo(request.Id);
    }

    [Test]
    public async Task RestartReconciliationPreservesInterruptedStageForExplicitResumeAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-restart-rec-{Guid.NewGuid():N}");
        var activityPath = Path.Combine(root, "activity.json");
        try
        {
            using var fixture = new WorkspaceFixture();
            fixture.Issues = fixture.Issues.Select(issue => issue with { Assignees = [], }).ToArray();
            var project = await fixture.RegisterAsync().ConfigureAwait(false);
            var observation = fixture.Service.State.Projects.Single();
            var source = observation.Issues.Issues.Single();
            var runtimeFixture = TaskPreparationServiceTests.PrepareAsyncTests.CreateRuntime(source);
            using var runtime = runtimeFixture.CreateService();
            var clock = new RuntimeTestClock(new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero));
            var taskStore = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
            using var activity = new AgentActivityService(new AgentActivityStore(new AgentActivityStoreOptions(activityPath)), clock);
            var service = new TaskPreparationService(
                fixture.Service,
                taskStore,
                runtimeFixture.CreateWorkflow(runtime),
                clock,
                null,
                activity);

            var prepared = await service.PrepareAsync(project, [source.Reference,], true, CancellationToken.None)
                .ConfigureAwait(false);
            await Assert.That(prepared.Status).IsEqualTo(PreparationStatus.Prepared);
            await Assert.That(activity.State.Messages.Any(item => item.EventKind == AgentActivityEventKind.TasksPrepared)).IsTrue();

            var attempt = new TaskWorkflowAttempt(
                1,
                TaskWorkflowAttemptState.Running,
                TaskWorkflowActor.Agent,
                clock.GetUtcNow(),
                null,
                null,
                null,
                []);
            var stage = new TaskWorkflowStage(1, "Slice 1 · Green", TaskWorkflowStageKind.Implementation, [attempt,]);
            var workflow = new TaskWorkflowRevision(1, 1, [stage,], []);
            var claim = await taskStore.BeginUnitOfWorkAsync(
                observation.Registration.ProjectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
            await using (claim.ConfigureAwait(false))
            {
                var updatedTasks = claim.Data.Tasks.Select(item => item with { WorkflowRevisions = [workflow,], }).ToArray();
                await claim.CommitAsync(claim.Data with { Tasks = updatedTasks, }, CancellationToken.None).ConfigureAwait(false);
            }

            await service.ReconcileAfterRestartAsync(project, CancellationToken.None).ConfigureAwait(false);

            var reloaded = await taskStore.ReadAsync(
                observation.Registration.ProjectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
            var reconciledAttempt = reloaded.Tasks[0].WorkflowRevisions![^1].Stages[0].Attempts[0];
            await Assert.That(reconciledAttempt.State).IsEqualTo(TaskWorkflowAttemptState.Interrupted);
            await Assert.That(reconciledAttempt.FinishedAt).IsNotNull();
            await Assert.That(reloaded.Tasks[0].LastControlAction).IsEqualTo(TaskControlAction.Pause);
            await Assert.That(TaskPreparationService.IsPendingStart(reloaded.Tasks[0], reloaded.Tasks)).IsFalse();

            await Assert.That(activity.State.Messages.Any(item =>
                item.EventKind == AgentActivityEventKind.TaskRecoveryNeedsAttention
                && item.Attention == AgentActivityAttention.ActionRequired)).IsTrue();

            clock.Advance(TimeSpan.FromSeconds(1));
            await service.QueueAsync(project, reloaded.Tasks[0].Id, CancellationToken.None).ConfigureAwait(false);
            await service.ReconcileAfterRestartAsync(project, CancellationToken.None).ConfigureAwait(false);
            var resumed = await taskStore.ReadAsync(
                observation.Registration.ProjectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(TaskPreparationService.IsPendingStart(resumed.Tasks[0], resumed.Tasks)).IsTrue();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }
}