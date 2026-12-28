// -----------------------------------------------------------------------
// <copyright file="ApplyRevisionAsyncTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests.TaskPreparationServiceTests;

internal sealed class ApplyRevisionAsyncTests
{
    /// <summary>Appends only an approved, exact revision and makes a repeated approval idempotent after reopening.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task ApprovedRevisionRetainsTaskIdentityAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = PrepareAsyncTests.CreateRuntime(source);
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var path = Path.Combine(fixture.Root, "task-state");
        var store = new FileTaskRepository(path);
        var service = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System);
        var initial = await service.PrepareAsync(project, [source.Reference,], true, CancellationToken.None).ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var scope = new ChatContext(fixture.Service.State.Manifest!.WorkspaceId, project, initial.TaskIds.Single());
        var original = (await store.ReadAsync(projectStateId, project, fixture.Checkout,
            CancellationToken.None).ConfigureAwait(false)).Tasks.Single();
        var revision = original.Current with { Revision = 2, Objective = "Implement the result with explicit validation", };
        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = JsonSerializer.Serialize(revision with { Context = "test-token", }, PlannerJsonContext.Default.TaskDefinition),
        };
        await Assert.That(() => service.ProposeRevisionAsync(scope, "Revise context", CancellationToken.None))
            .Throws<InvalidDataException>();
        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = JsonSerializer.Serialize(revision with { AcceptanceCriteria = [], }, PlannerJsonContext.Default.TaskDefinition),
        };
        await Assert.That(() => service.ProposeRevisionAsync(scope, "Remove acceptance criteria", CancellationToken.None))
            .Throws<InvalidDataException>();
        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = JsonSerializer.Serialize(revision, PlannerJsonContext.Default.TaskDefinition),
        };
        var draft = await service.ProposeRevisionAsync(scope, "Explicit validation", CancellationToken.None).ConfigureAwait(false);
        var proposalId = Guid.NewGuid();
        var invalid = new OwnerApprovalReceipt(scope, proposalId, 1, AgentEffect.ReviseTaskDefinition, "wrong", draft.ContextDigest,
            DateTimeOffset.UtcNow);
        await Assert.That(() => service.ApplyRevisionAsync(draft, invalid, CancellationToken.None)).ThrowsException();
        var receipt = new OwnerApprovalReceipt(scope, proposalId, 1, AgentEffect.ReviseTaskDefinition, draft.PayloadDigest,
            draft.ContextDigest, DateTimeOffset.UtcNow);
        fixture.TargetRevisionOverride = new('c', 40);
        await Assert.That(() => service.ApplyRevisionAsync(draft, receipt, CancellationToken.None)).Throws<InvalidOperationException>();
        var unchanged = await store.ReadAsync(projectStateId, project, fixture.Checkout,
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(unchanged.Tasks.Single().Revisions.Count).IsEqualTo(1);
        fixture.TargetRevisionOverride = null;
        await service.ApplyRevisionAsync(draft, receipt, CancellationToken.None).ConfigureAwait(false);
        var reopened = new TaskPreparationService(fixture.Service, new FileTaskRepository(path), agents, TimeProvider.System);
        await reopened.ApplyRevisionAsync(draft, receipt, CancellationToken.None).ConfigureAwait(false);
        var updated = await store.ReadAsync(projectStateId, project, fixture.Checkout,
            CancellationToken.None).ConfigureAwait(false);
        var task = updated.Tasks.Single();
        await Assert.That(task.Id).IsEqualTo(original.Id);
        await Assert.That(task.QueueOrder).IsEqualTo(original.QueueOrder);
        await Assert.That(task.Revisions.Count).IsEqualTo(2);
        await Assert.That(VerifiedTaskAdmission.DefinitionDigest(task.Revisions[0]))
            .IsEqualTo(VerifiedTaskAdmission.DefinitionDigest(original.Current));
        await Assert.That(task.Current.Objective).IsEqualTo(revision.Objective);
        await Assert.That(updated.Preparations.Single().Receipts!.Single().Id).IsEqualTo(initial.Receipts!.Single().Id);
        await Assert.That(updated.RevisionReceipts!.Single().ProposalId).IsEqualTo(proposalId);
        var file = Path.Combine(fixture.Checkout, ".devagents", "tasks", "index.json");
        var node = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(file, CancellationToken.None).ConfigureAwait(false))!;
        node["revisionReceipts"]![0]!["definitionDigest"] = "changed";
        await File.WriteAllTextAsync(file, node.ToJsonString(), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => store.ReadAsync(projectStateId, project, fixture.Checkout,
            CancellationToken.None)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task HumanEditPreservesCoverageAndRequiresPausedOrBacklogAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = PrepareAsyncTests.CreateRuntime(source);
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var path = Path.Combine(fixture.Root, "task-state");
        var store = new FileTaskRepository(path);
        var service = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System);
        var prepared = await service.PrepareAsync(project, [source.Reference,], true, CancellationToken.None).ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var original = (await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false)).Tasks.Single();
        var current = original.Current;
        var edit = new TaskDefinitionEdit("Owner-confirmed change", current.Objective, current.Context,
            current.Scope, current.Constraints, current.AcceptanceCriteria, current.Deliverable,
            TaskDeliveryMode.PullRequestSquashMerge);
        await Assert.That(() => service.EditDefinitionAsync(fixture.Root, projectStateId, project, original.Id, 1,
            edit, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await service.ControlAsync(project, original.Id, TaskControlAction.Pause, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => service.EditDefinitionAsync(fixture.Root, Guid.NewGuid(), project, original.Id, 1, edit,
            CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => service.EditDefinitionAsync(fixture.Root, projectStateId, project, original.Id, 1,
            edit with { AcceptanceCriteria = [], }, CancellationToken.None)).Throws<InvalidDataException>();
        await service.EditDefinitionAsync(fixture.Root, projectStateId, project, original.Id, 1, edit, CancellationToken.None)
            .ConfigureAwait(false);
        var reopened = new TaskPreparationService(fixture.Service, new FileTaskRepository(path), agents, TimeProvider.System);
        await Assert.That(() => reopened.EditDefinitionAsync(fixture.Root, projectStateId, project, original.Id, 1,
            edit, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await reopened.EditDefinitionAsync(fixture.Root, projectStateId, project, original.Id, 2, edit, CancellationToken.None)
            .ConfigureAwait(false);
        var updated = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var task = updated.Tasks.Single();
        await Assert.That(task.Revisions.Count).IsEqualTo(2);
        await Assert.That(task.Current.Title).IsEqualTo(edit.Title);
        await Assert.That(task.Current.DeliveryMode).IsEqualTo(TaskDeliveryMode.PullRequestSquashMerge);
        await Assert.That(task.Current.Sources.Single().Source).IsEqualTo(current.Sources.Single().Source);
        await Assert.That(task.LastControlAction).IsEqualTo(TaskControlAction.Pause);
        await Assert.That(updated.RevisionReceipts!.Single().HumanEdited).IsTrue();
        await Assert.That(updated.RevisionReceipts!.Single().Attempt).IsNull();
        await Assert.That(updated.Preparations.Single().Receipts!.Single().Id).IsEqualTo(prepared.Receipts!.Single().Id);
        var file = Path.Combine(fixture.Checkout, ".devagents", "tasks", "index.json");
        var node = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(file, CancellationToken.None)
            .ConfigureAwait(false))!;
        node["revisionReceipts"]![0]!["payloadDigest"] = "changed";
        await File.WriteAllTextAsync(file, node.ToJsonString(), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidDataException>();
    }

    [Test]
    public async Task HumanEditCanAddChangeKindAndRemoveAcceptanceCriteriaAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = PrepareAsyncTests.CreateRuntime(source);
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var path = Path.Combine(fixture.Root, "task-state");
        var store = new FileTaskRepository(path);
        var service = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System);
        await service.PrepareAsync(project, [source.Reference,], false, CancellationToken.None).ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var original = (await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false)).Tasks.Single();
        var current = original.Current;
        var first = current.AcceptanceCriteria[0];

        var added = new TaskDefinitionEdit(current.Title, current.Objective, current.Context, current.Scope, current.Constraints,
            [first with { Kind = TaskCriterionKind.Frame, },
                new("AC-owner-1", "Owner-added edge verification", "Run the focused edge test", TaskCriterionKind.Outcome),],
            current.Deliverable);
        await service.EditDefinitionAsync(fixture.Root, projectStateId, project, original.Id, 1, added, CancellationToken.None)
            .ConfigureAwait(false);

        var removed = new TaskDefinitionEdit(current.Title, current.Objective, current.Context, current.Scope, current.Constraints,
            [new("AC-owner-1", "Owner-added edge verification", "Run the focused edge test", TaskCriterionKind.Outcome),],
            current.Deliverable);
        await service.EditDefinitionAsync(fixture.Root, projectStateId, project, original.Id, 2, removed, CancellationToken.None)
            .ConfigureAwait(false);

        var reopened = new FileTaskRepository(path);
        var updated = await reopened.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        var task = updated.Tasks.Single();
        await Assert.That(task.Current.Revision).IsEqualTo(2);
        await Assert.That(task.Revisions.Count).IsEqualTo(2);
        await Assert.That(task.Current.AcceptanceCriteria.Count).IsEqualTo(1);
        await Assert.That(task.Current.AcceptanceCriteria.Single().Id).IsEqualTo("AC-owner-1");
        await Assert.That(task.Current.Sources.Single().Source).IsEqualTo(current.Sources.Single().Source);
        await Assert.That(task.Current.Sources.Single().Coverage).IsEmpty();
    }
}