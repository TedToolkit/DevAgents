// -----------------------------------------------------------------------
// <copyright file="PrepareAsyncTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests.TaskPreparationServiceTests;

internal sealed class PrepareAsyncTests
{
    [Test]
    public async Task PreparesInAnotherRegisteredWorkspaceWithoutChangingTheOpenWorkspaceAsync()
    {
        using var fixture = new WorkspaceFixture();
        fixture.Issues = fixture.Issues.Select(issue => issue with { Assignees = [], }).ToArray();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var observation = fixture.Service.State.Projects.Single();
        var source = observation.Issues.Issues.Single();
        var runtimeFixture = CreateRuntime(source);
        using var runtime = runtimeFixture.CreateService();
        var service = new TaskPreparationService(fixture.Service, new FileTaskRepository(Path.Combine(fixture.Root, "task-state")),
            runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
        var other = Path.Combine(fixture.Root, "other-workspace");
        Directory.CreateDirectory(other);
        await fixture.Service.OpenAsync(other, CancellationToken.None).ConfigureAwait(false);
        var openWorkspace = fixture.Service.State.Root;

        var result = await service.PrepareInWorkspaceAsync(fixture.Root, observation.Registration.ProjectStateId, project,
            [source.Reference,], true, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(PreparationStatus.Prepared);
        await Assert.That(result.Queue).IsTrue();
        await Assert.That(fixture.Service.State.Root).IsEqualTo(openWorkspace);

        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        var tasks = await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(tasks.Tasks.Single().Task.QueueOrder).IsNotNull();
    }

    /// <summary>
    /// Repeating a completed selection reuses the admitted Task and upgrades only its queue intent.
    /// </summary>
    [Test]
    public async Task ReusesPreparedTaskAfterReopenAsync()
    {
        using var fixture = new WorkspaceFixture();
        fixture.Issues = fixture.Issues.Select(issue => issue with { Assignees = [], }).ToArray();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        await Assert.That(source.IsCandidate).IsTrue();
        var runtimeFixture = CreateRuntime(source);
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var statePath = Path.Combine(fixture.Root, "task-state");
        var service = new TaskPreparationService(fixture.Service, new FileTaskRepository(statePath), agents, TimeProvider.System);
        TaskIssueSelection[] selection = [new(source.Issue.Id, source.Revision),];
        var result = await service.PrepareAsync(project, selection, false, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(PreparationStatus.Prepared);
        var initialReceipt = result.Receipts!.Single();
        await Assert.That(initialReceipt.Checks).Contains(PreparationCheck.StructuredPlannerResult);
        await Assert.That(initialReceipt.Checks).Contains(PreparationCheck.AtomicAdmission);
        await Assert.That(initialReceipt.Sources.Single().Source.Revision).IsEqualTo(source.Revision);
        await Assert.That(initialReceipt.AttemptDigest).IsNotNull();
        var read = await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(read.Tasks.Single().Status).IsEqualTo(PreparedTaskStatus.Backlog);
        var id = read.Tasks.Single().Task.Id;
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.OpenAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.RefreshAsync(project, CancellationToken.None).ConfigureAwait(false);
        var reopened = new TaskPreparationService(fixture.Service, new FileTaskRepository(statePath), agents, TimeProvider.System);
        await Assert.That(() => reopened.PrepareAsync(project, selection, true, CancellationToken.None))
            .Throws<InvalidOperationException>();
        var restored = await reopened.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(restored.Preparations.Single().Receipts!.Single().Id).IsEqualTo(initialReceipt.Id);
        await Assert.That(restored.Tasks.Single().Task.Id).IsEqualTo(id);
        await Assert.That(restored.Tasks.Single().Status).IsEqualTo(PreparedTaskStatus.Backlog);
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(1);
        await Assert.That(restored.IssueSnapshots.Single().Issue.Body).IsEqualTo(source.Issue.Body);
        await Assert.That(restored.Tasks.Single().Task.Current.Sources.Single().Source).IsEqualTo(source.Reference);
        await Assert.That(restored.Inventories.Single().Source).IsEqualTo(source.Reference);

        var tasksDirectory = Path.Combine(fixture.Checkout, ".devagents", "tasks");
        var indexFile = Path.Combine(tasksDirectory, "index.json");
        using var indexDocument = JsonDocument.Parse(await File.ReadAllTextAsync(indexFile, CancellationToken.None).ConfigureAwait(false));
        var index = indexDocument.RootElement;
        await Assert.That(index.GetProperty("schemaVersion").GetInt32()).IsEqualTo(4);
        await Assert.That(index.GetProperty("issueSnapshots").GetArrayLength()).IsEqualTo(1);
        await Assert.That(index.GetProperty("inventories").GetArrayLength()).IsEqualTo(1);
        var taskFile = Path.Combine(tasksDirectory, "items", $"task-{id}.json");
        using var taskDocument = JsonDocument.Parse(await File.ReadAllTextAsync(taskFile, CancellationToken.None).ConfigureAwait(false));
        var persistedTaskSource = taskDocument.RootElement.GetProperty("revisions")[0].GetProperty("sources")[0];
        await Assert.That(persistedTaskSource.TryGetProperty("snapshot", out _)).IsFalse();
        await Assert.That(persistedTaskSource.GetProperty("source").GetProperty("issueId").GetInt64()).IsEqualTo(source.Issue.Id);
        await Assert.That(persistedTaskSource.GetProperty("coverage")[0].TryGetProperty("requirement", out _)).IsFalse();
        var prepFile = Path.Combine(tasksDirectory, "preparations", $"prep-{result.Id:N}.json");
        using var prepDocument = JsonDocument.Parse(await File.ReadAllTextAsync(prepFile, CancellationToken.None).ConfigureAwait(false));
        var persistedRequest = prepDocument.RootElement;
        await Assert.That(persistedRequest.GetProperty("sources")[0].TryGetProperty("issue", out _)).IsFalse();
        await Assert.That(persistedRequest.GetProperty("receipts")[0].TryGetProperty("checks", out _)).IsFalse();
    }

    /// <summary>
    /// An unresolved Planner response is persisted and exposed without creating an executable Task.
    /// </summary>
    [Test]
    public async Task PersistsClarificationAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var proposal = new PlannerProposal([new(source.Issue.Id, source.Revision, [new("r1", "Clarify result"),]),], [], [],
            [new(source.Issue.Id, source.Revision, "r1", "What result is required?"),], "A missing requirement");
        var runtimeFixture = CreateRuntime(source);
        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = JsonSerializer.Serialize(proposal, PlannerJsonContext.Default.PlannerProposal),
        };
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var statePath = Path.Combine(fixture.Root, "task-state");
        var service = new TaskPreparationService(fixture.Service, new FileTaskRepository(statePath), agents, TimeProvider.System);
        var result = await service.PrepareAsync(project, [new(source.Issue.Id, source.Revision),], true, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(PreparationStatus.NeedsInput);
        await Assert.That(result.Questions.Single().Question).IsEqualTo("What result is required?");
        var receipt = result.Receipts!.Single();
        await Assert.That(receipt.TaskRevisions.Count).IsEqualTo(0);
        await Assert.That(receipt.Checks).Contains(PreparationCheck.AtomicPreparation);
        await Assert.That(receipt.Checks.Contains(PreparationCheck.AtomicAdmission)).IsFalse();
        await Assert.That(receipt.Sources.Single().Source.IssueId).IsEqualTo(source.Issue.Id);
        await Assert.That(receipt.Sources.Single().InventoryDigest).IsNotNull();
        var restored = await new TaskPreparationService(fixture.Service, new FileTaskRepository(statePath), agents, TimeProvider.System)
            .ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(restored.Tasks.Count).IsEqualTo(0);
        await Assert.That(restored.Preparations.Single().Id).IsEqualTo(result.Id);
        var claim = await new FileTaskRepository(statePath).BeginUnitOfWorkAsync(
            fixture.Service.State.Projects.Single().Registration.ProjectStateId,
            project, fixture.Checkout,
            CancellationToken.None).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var state = claim.Data;
            var inventory = state.Inventories.Single();
            var altered = inventory with { Requirements = [inventory.Requirements.Single() with { Kind = TaskCriterionKind.Frame, },], };
            await Assert.That(() => claim.CommitAsync(state with { Inventories = [altered,], }, CancellationToken.None))
                .Throws<InvalidOperationException>();
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CorrectsOnlyRuntimeSchemaFailuresAsync(bool schemaError)
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var agent = CreateRuntime(source);
        var prompts = new List<string>();
        agent.RunHook = (request, _) =>
        {
            prompts.Add(request.Prompt);
            return Task.FromResult(prompts.Count == 1 ? agent.Result with
            {
                Status = AgentRunStatus.Failed,
                InvalidStructuredOutput = schemaError,
                FinalResponse = null,
                Diagnostic = schemaError ? "Missing required property tasks." : "Permission denied.",
            } : agent.Result);
        };
        using var runtime = agent.CreateService();
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var service = new TaskPreparationService(fixture.Service, store, agent.CreateWorkflow(runtime), TimeProvider.System);
        var result = await service.PrepareAsync(project, [source.Reference,], false, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(prompts.Count).IsEqualTo(schemaError ? 2 : 1);
        await Assert.That(result.Status).IsEqualTo(schemaError ? PreparationStatus.Prepared : PreparationStatus.Failed);
        if (!schemaError)
        {
            return;
        }

        await Assert.That(prompts[1]).Contains("Missing required property tasks.");
        await Assert.That(result.TaskIds.Count).IsEqualTo(1);
    }

    /// <summary>
    /// An unparseable Planner result retains its attempt and can be retried without duplicating work or evidence.
    /// </summary>
    [Test]
    public async Task RetainsFailedAttemptAcrossSuccessfulRetryAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = CreateRuntime(source);
        var valid = runtimeFixture.Result;
        runtimeFixture.Result = valid with { FinalResponse = "invalid JSON", };
        using var runtime = runtimeFixture.CreateService();
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var service = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
        var failed = await service.PrepareAsync(project, [source.Reference,], true, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(failed.Status).IsEqualTo(PreparationStatus.Failed);
        await Assert.That(failed.Attempts.Single().StructuredProposal).IsNull();
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(4);
        await Assert.That(failed.Diagnostic).Contains("after 3 corrections");
        await Assert.That(failed.TaskIds.Count).IsEqualTo(0);

        runtimeFixture.Result = valid;
        var retried = await service.PrepareAsync(project, [source.Reference,], false, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(retried.Id).IsEqualTo(failed.Id);
        await Assert.That(retried.Status).IsEqualTo(PreparationStatus.Prepared);
        await Assert.That(retried.Attempts.Count).IsEqualTo(2);
        await Assert.That(VerifiedTaskAdmission.AttemptDigest(retried.Attempts[0]))
            .IsEqualTo(VerifiedTaskAdmission.AttemptDigest(failed.Attempts[0]));
        await Assert.That(retried.Receipts!.Single().AttemptDigest).IsEqualTo(VerifiedTaskAdmission.AttemptDigest(retried.Attempts[1]));
        await Assert.That(retried.TaskIds.Count).IsEqualTo(1);
        var view = await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(view.Tasks.Single().Task.QueueOrder).IsNull();
    }

    /// <summary>
    /// A partial admission cannot be promoted to Prepared without allocating the remaining frozen requirement.
    /// </summary>
    [Test]
    public async Task PartialPreparationCannotClaimCompletionAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = CreateRuntime(source);
        var proposal = JsonSerializer.Deserialize(runtimeFixture.Result.FinalResponse!, PlannerJsonContext.Default.PlannerProposal)!;
        var inventory = proposal.Inventories.Single();
        proposal = proposal with
        {
            Inventories = [inventory with { Requirements = [.. inventory.Requirements, new("r2", "Clarify other result"),], },],
            UnresolvedRequirements = [new(source.Issue.Id, source.Revision, "r2", "What other result is required?"),],
        };
        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = JsonSerializer.Serialize(proposal, PlannerJsonContext.Default.PlannerProposal),
        };
        using var runtime = runtimeFixture.CreateService();
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var service = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
        var result = await service.PrepareAsync(project, [new(source.Issue.Id, source.Revision),], true, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(PreparationStatus.NeedsInput);
        await Assert.That(result.TaskIds.Count).IsEqualTo(1);
        var claim = await store.BeginUnitOfWorkAsync(fixture.Service.State.Projects.Single().Registration.ProjectStateId,
            project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var forged = result with { Status = PreparationStatus.Prepared, Questions = [], };
            var state = claim.Data with { Preparations = [forged,], };
            await Assert.That(() => TaskProjectData.Validate(state, state.WorkspaceId, state.Project)).Throws<InvalidDataException>();
            await Assert.That(() => claim.CommitAsync(state, CancellationToken.None)).Throws<InvalidOperationException>();
        }
    }

    /// <summary>
    /// Concurrent preparation requests converge on a single durable Task and runtime turn.
    /// </summary>
    [Test]
    public async Task ConcurrentPreparationReusesCommittedCoverageAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = CreateRuntime(source);
        using var runtime = runtimeFixture.CreateService();
        var service = new TaskPreparationService(fixture.Service, new FileTaskRepository(Path.Combine(fixture.Root, "task-state")),
            runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
        TaskIssueSelection[] selection = [new(source.Issue.Id, source.Revision),];
        var first = service.PrepareAsync(project, selection, false, CancellationToken.None);
        var second = service.PrepareAsync(project, selection, false, CancellationToken.None);
        await Assert.That(() => Task.WhenAll(first, second)).Throws<InvalidOperationException>();
        await Assert.That(first.IsCompletedSuccessfully != second.IsCompletedSuccessfully).IsTrue();
        var view = await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(view.Tasks.Count).IsEqualTo(1);
        await Assert.That(view.Tasks[0].Status).IsEqualTo(PreparedTaskStatus.Backlog);
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(1);
    }

    /// <summary>
    /// A local registration change after Planner dispatch fences the obsolete result and retains the failed attempt.
    /// </summary>
    [Test]
    public async Task RegistrationChangeFencesAdmissionAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = CreateRuntime(source);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runtimeFixture.RunHook = async (_, cancellationToken) =>
        {
            started.TrySetResult();
            await resume.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return runtimeFixture.Result;
        };
        using var runtime = runtimeFixture.CreateService();
        var service = new TaskPreparationService(fixture.Service, new FileTaskRepository(Path.Combine(fixture.Root, "task-state")),
            runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
        var preparation = service.PrepareAsync(project, [new(source.Issue.Id, source.Revision),], false, CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        try
        {
            var registration = fixture.Service.State.Projects.Single().Registration with { IssueSyncIntervalSeconds = 120, };
            await fixture.Service.UpdateSettingsAsync(registration, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            resume.TrySetResult();
        }

        var result = await preparation.ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(PreparationStatus.Failed);
        await Assert.That(result.Attempts.Count).IsEqualTo(1);
        var view = await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(view.Tasks.Count).IsEqualTo(0);
    }

    /// <summary>
    /// Queueing rejects an obsolete source revision and preserves the original backlog Task.
    /// </summary>
    [Test]
    public async Task SourceChangeFencesExplicitQueueAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = CreateRuntime(source);
        using var runtime = runtimeFixture.CreateService();
        var service = new TaskPreparationService(fixture.Service, new FileTaskRepository(Path.Combine(fixture.Root, "task-state")),
            runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
        var prepared = await service.PrepareAsync(project, [new(source.Issue.Id, source.Revision),], false, CancellationToken.None)
            .ConfigureAwait(false);
        fixture.Issues = [source.Issue with { Body = "Changed requirements", },];
        await fixture.Service.RefreshAsync(project, CancellationToken.None).ConfigureAwait(false);
        var updated = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        runtimeFixture.Result = CreateRuntime(updated).Result;
        var retry = await service.PrepareAsync(project, [new(updated.Issue.Id, updated.Revision),], true, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(retry.Status).IsEqualTo(PreparationStatus.Prepared);
        await Assert.That(retry.TaskIds.Single()).IsNotEqualTo(prepared.TaskIds.Single());
        using var coordinator = new TaskWorkflowExecutionCoordinator(fixture.Service,
            new FileTaskRepository(Path.Combine(fixture.Root, "task-state")), runtimeFixture.CreateWorkflow(runtime),
            new GitTaskWorktreeManager(), new DeterministicTaskVerificationRunner(), TimeProvider.System);
        var dispatch = new TaskPreparationService(fixture.Service, new FileTaskRepository(Path.Combine(fixture.Root, "task-state")),
            runtimeFixture.CreateWorkflow(runtime), TimeProvider.System, null, workflowCoordinator: coordinator);
        await dispatch.QueueAsync(project, prepared.TaskIds.Single(), CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(fixture.Service.State.Projects.Single().Registration.ProjectStateId, prepared.TaskIds.Single(),
            CancellationToken.None).ConfigureAwait(false);
        var view = await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(view.Tasks.Count).IsEqualTo(2);
        var original = view.Tasks.Single(item => item.Task.Id == prepared.TaskIds.Single());
        await Assert.That(original.Task.QueueOrder).IsNotNull();
        await Assert.That(original.Task.WorkflowRevisions!.Single().Stages.Single().Attempts.Single().State)
            .IsEqualTo(TaskWorkflowAttemptState.NeedsInput);
        await Assert.That(original.Task.Current.Sources.Single().Source).IsEqualTo(source.Reference);
        await Assert.That(view.IssueSnapshots.Count).IsEqualTo(2);
        var current = view.Tasks.Single(item => item.Task.Id == retry.TaskIds.Single());
        await Assert.That(current.Task.Current.Sources.Single().Source).IsEqualTo(updated.Reference);
        await Assert.That(current.Status).IsEqualTo(PreparedTaskStatus.Ready);
    }

    [Test]
    public async Task AlternateTargetReadinessTracksNativeBranchAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var proposal = new PlannerProposal([new(source.Issue.Id, source.Revision, [new("r1", "Release result", "release"),]),],
            [new("task", "development", "Release result", "Release objective", "Context", ["Scope",], ["TDD",],
                [new("criterion", "Release result verified", "Run verification"),], "release",
                [new(source.Issue.Id, source.Revision, "r1", ["criterion",]),], [], "Release delivery"),], [], [], "Release");
        var runtimeFixture = CreateRuntime(source);
        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = JsonSerializer.Serialize(proposal, PlannerJsonContext.Default.PlannerProposal),
        };
        using var runtime = runtimeFixture.CreateService();
        var service = new TaskPreparationService(fixture.Service, new FileTaskRepository(Path.Combine(fixture.Root, "task-state")),
            runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
        var result = await service.PrepareAsync(project, [new(source.Issue.Id, source.Revision),], true, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(PreparationStatus.Prepared);
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(2);
        await Assert.That(runtimeFixture.LastRequest!.Prompt.Contains("Branch:", StringComparison.Ordinal)).IsTrue();
        await Assert.That(runtimeFixture.LastRequest!.Prompt.Contains("release", StringComparison.Ordinal)).IsTrue();
        var ready = (await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single();
        await Assert.That(ready.Status).IsEqualTo(PreparedTaskStatus.Ready);
        await Assert.That(ready.Task.Current.TargetBranch).IsEqualTo("release");

        fixture.UnavailableBranch = "release";
        var blocked = (await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single();
        await Assert.That(blocked.Status).IsEqualTo(PreparedTaskStatus.Blocked);
        await Assert.That(blocked.Task.QueueOrder).IsEqualTo(ready.Task.QueueOrder);

        fixture.UnavailableBranch = null;
        var restored = (await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single();
        await Assert.That(restored.Status).IsEqualTo(PreparedTaskStatus.Ready);
        await Assert.That(restored.Task.QueueOrder).IsEqualTo(ready.Task.QueueOrder);
    }

    /// <summary>
    /// An equivalent native Issue added later attaches to a persisted existing Task revision.
    /// </summary>
    [Test]
    public async Task ReusesExistingTaskAcrossDistinctSourceRevisionsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = CreateRuntime(source);
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var path = Path.Combine(fixture.Root, "task-state");
        var service = new TaskPreparationService(fixture.Service, new FileTaskRepository(path), agents, TimeProvider.System);
        var prepared = await service.PrepareAsync(project, [new(source.Issue.Id, source.Revision),], false, CancellationToken.None)
            .ConfigureAwait(false);
        var prior = (await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single().Task;
        var secondNative = source.Issue with { Id = 92, Number = 2, Url = new("https://github.com/owner/repo/issues/2"), };
        fixture.Issues = [source.Issue, secondNative,];
        await fixture.Service.RefreshAsync(project, CancellationToken.None).ConfigureAwait(false);
        var second = fixture.Service.State.Projects.Single().Issues.Issues.Single(item => item.Issue.Id == secondNative.Id);
        var reuse = new PlannerProposal([new(second.Issue.Id, second.Revision, [new("r1", "Equivalent work"),]),], [],
            [new(prior.Id, prior.Current.Revision, [new(second.Issue.Id, second.Revision, "r1",
                [prior.Current.AcceptanceCriteria.Single().Id,]),]),], [], "Equivalent outcome.");
        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = JsonSerializer.Serialize(reuse, PlannerJsonContext.Default.PlannerProposal),
        };
        var linked = await service.PrepareAsync(project, [new(second.Issue.Id, second.Revision),], true, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(linked.TaskIds.Single()).IsEqualTo(prepared.TaskIds.Single());
        var reopened = new TaskPreparationService(fixture.Service, new FileTaskRepository(path), agents, TimeProvider.System);
        var task = (await reopened.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single().Task;
        await Assert.That(task.Id).IsEqualTo(prior.Id);
        await Assert.That(task.Revisions.Count).IsEqualTo(2);
        await Assert.That(task.Current.Sources.Count).IsEqualTo(2);
        var receipt = linked.Receipts!.Single();
        await Assert.That(receipt.TaskRevisions.Single().DefinitionRevision).IsEqualTo(2);
        await Assert.That(receipt.TaskRevisions.Single().DefinitionDigest).IsEqualTo(VerifiedTaskAdmission.DefinitionDigest(task.Current));
        await Assert.That(task.QueueOrder).IsNull();
    }

    /// <summary>
    /// Repeating a covered selection after target drift preserves the Task and exposes withheld queue admission.
    /// </summary>
    [Test]
    public async Task ObsoleteTargetDoesNotDuplicateOrQueueTaskAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = CreateRuntime(source);
        using var runtime = runtimeFixture.CreateService();
        var service = new TaskPreparationService(fixture.Service, new FileTaskRepository(Path.Combine(fixture.Root, "task-state")),
            runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
        TaskIssueSelection[] selection = [new(source.Issue.Id, source.Revision),];
        await service.PrepareAsync(project, selection, false, CancellationToken.None).ConfigureAwait(false);
        fixture.TargetRevisionOverride = new('c', 40);
        await Assert.That(() => service.PrepareAsync(project, selection, true, CancellationToken.None))
            .Throws<InvalidOperationException>();
        var view = await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(view.Tasks.Single().Task.QueueOrder).IsNull();
        await Assert.That(view.Tasks.Single().CanQueue).IsTrue();
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(1);
    }

    /// <summary>
    /// An ordinary state update cannot revise a verified receipt and a corrupted definition digest cannot reopen.
    /// </summary>
    [Test]
    public async Task ReceiptBindingCannotBeBypassedAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = CreateRuntime(source);
        using var runtime = runtimeFixture.CreateService();
        var path = Path.Combine(fixture.Root, "task-state");
        var store = new FileTaskRepository(path);
        var service = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
        var prepared = await service.PrepareAsync(project, [new(source.Issue.Id, source.Revision),], false, CancellationToken.None)
            .ConfigureAwait(false);
        var workspaceId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var receipt = prepared.Receipts!.Single();
        var claim = await store.BeginUnitOfWorkAsync(workspaceId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var changed = receipt with { AttemptDigest = "changed", };
            var corrupted = prepared with { Receipts = [changed,], };
            var current = claim.Data;
            await Assert.That(() => claim.CommitAsync(current with { Preparations = [corrupted,], }, CancellationToken.None))
                .Throws<InvalidOperationException>();
            var changedAttempt = prepared.Attempts.Single() with { ToolCalls = [], SessionId = "changed", };
            var alteredAttempt = prepared with { Attempts = [changedAttempt,], };
            await Assert.That(() => claim.CommitAsync(current with { Preparations = [alteredAttempt,], }, CancellationToken.None))
                .Throws<InvalidOperationException>();
            var inventory = current.Inventories.Single();
            var changedInventory = inventory with { Requirements = [.. inventory.Requirements, new("added", "Other", "main"),], };
            await Assert.That(() => claim.CommitAsync(current with { Inventories = [changedInventory,], }, CancellationToken.None))
                .Throws<InvalidOperationException>();
            var snapshot = current.IssueSnapshots.Single();
            var changedSnapshot = snapshot with { Issue = snapshot.Issue with { Url = new("https://github.com/other/issues/1"), }, };
            await Assert.That(() => claim.CommitAsync(current with { IssueSnapshots = [changedSnapshot,], }, CancellationToken.None))
                .Throws<InvalidOperationException>();
            await Assert.That(claim.Data.Preparations.Single().Receipts!.Single().Id).IsEqualTo(receipt.Id);
            var duplicate = current.Tasks.Single() with { Id = current.Tasks.Single().Id + 1, };
            await Assert.That(() => claim.CommitAsync(current with { Tasks = [.. current.Tasks, duplicate,], }, CancellationToken.None))
                .Throws<InvalidOperationException>();

            var context = await fixture.Service.CaptureTaskContextAsync(project, [new(source.Issue.Id, source.Revision),],
                CancellationToken.None).ConfigureAwait(false);
            var targets = new Dictionary<string, string>(StringComparer.Ordinal) { [context.Target.Branch] = context.Target.Revision, };
            var admission = VerifiedTaskAdmission.Create(current, current, prepared, context, targets, false, DateTimeOffset.UtcNow);
            var materialized = admission.Materialize();
            var task = materialized.Tasks.Single();
            var forged = task.Current with { Objective = "Changed after admission", };
            ((IList<PreparedTask>)materialized.Tasks)[0] = task with { Revisions = [forged,], };
            var materializedRequest = materialized.Preparations.Single();
            var forgedReceipts = materializedRequest.Receipts!.Select(item => item with
            {
                TaskRevisions = [new(task.Id, forged.Revision, VerifiedTaskAdmission.DefinitionDigest(forged)),],
            }).ToArray();
            ((IList<TaskPreparation>)materialized.Preparations)[0] = materializedRequest with { Receipts = forgedReceipts, };
            await claim.AdmitAsync(admission, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(claim.Data.Tasks.Single().Current.Objective).IsEqualTo(task.Current.Objective);
            await Assert.That(claim.Data.Preparations.Single().Receipts!.Count).IsEqualTo(2);
        }

        var indexFile = Path.Combine(fixture.Checkout, ".devagents", "tasks", "index.json");
        var originalIndex = await File.ReadAllTextAsync(indexFile, CancellationToken.None).ConfigureAwait(false);
        var prepFile = Path.Combine(fixture.Checkout, ".devagents", "tasks", "preparations", $"prep-{prepared.Id:N}.json");
        var originalPrep = await File.ReadAllTextAsync(prepFile, CancellationToken.None).ConfigureAwait(false);
        var node = System.Text.Json.Nodes.JsonNode.Parse(originalPrep)!;
        node["receipts"]![1]!["sources"]![0]!["inventoryDigest"] = null;
        await File.WriteAllTextAsync(prepFile, node.ToJsonString(), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => store.ReadAsync(workspaceId, project, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidDataException>();
        await File.WriteAllTextAsync(prepFile, originalPrep, CancellationToken.None).ConfigureAwait(false);
        node = System.Text.Json.Nodes.JsonNode.Parse(originalIndex)!;
        node["issueSnapshots"]![0]!["issue"]!["url"] = "https://github.com/other/issues/1";
        await File.WriteAllTextAsync(indexFile, node.ToJsonString(), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => store.ReadAsync(workspaceId, project, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidDataException>();
        node = System.Text.Json.Nodes.JsonNode.Parse(originalIndex)!;
        node["issueSnapshots"] = new System.Text.Json.Nodes.JsonArray();
        await File.WriteAllTextAsync(indexFile, node.ToJsonString(), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => store.ReadAsync(workspaceId, project, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidDataException>();
        node = System.Text.Json.Nodes.JsonNode.Parse(originalIndex)!;
        var snapshots = node["issueSnapshots"]!.AsArray();
        snapshots.Add(snapshots[0]!.DeepClone());
        await File.WriteAllTextAsync(indexFile, node.ToJsonString(), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => store.ReadAsync(workspaceId, project, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidDataException>();
        await File.WriteAllTextAsync(indexFile, originalIndex, CancellationToken.None).ConfigureAwait(false);
        node = System.Text.Json.Nodes.JsonNode.Parse(originalPrep)!;
        node["attempts"]![0]!["sessionId"] = "changed";
        await File.WriteAllTextAsync(prepFile, node.ToJsonString(), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => store.ReadAsync(workspaceId, project, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidDataException>();
        node = System.Text.Json.Nodes.JsonNode.Parse(originalPrep)!;
        node["receipts"]![0]!["taskRevisions"]![0]!["definitionDigest"] = "changed";
        var invalid = node.ToJsonString();
        await File.WriteAllTextAsync(prepFile, invalid, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => store.ReadAsync(workspaceId, project, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidDataException>();
        await Assert.That(await File.ReadAllTextAsync(prepFile, CancellationToken.None).ConfigureAwait(false)).IsEqualTo(invalid);
    }

    /// <summary>
    /// An unpublished legacy schema cannot be silently replaced by an empty state that permits duplicated work.
    /// </summary>
    [Test]
    public async Task PreservesUnsupportedLegacyStateAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = CreateRuntime(source);
        using var runtime = runtimeFixture.CreateService();
        var path = Path.Combine(fixture.Root, "task-state");
        var store = new FileTaskRepository(path);
        var service = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
        var prepared = await service.PrepareAsync(project, [source.Reference,], false, CancellationToken.None).ConfigureAwait(false);
        var file = Path.Combine(fixture.Checkout, ".devagents", "tasks", "index.json");
        const string legacy = "{ \"schemaVersion\": 1, \"tasks\": [] }";
        await File.WriteAllTextAsync(file, legacy, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => service.ReadAsync(project, CancellationToken.None)).Throws<InvalidDataException>();
        await Assert.That(() => service.PrepareAsync(project, [source.Reference,], false, CancellationToken.None))
            .Throws<InvalidDataException>();
        await Assert.That(() => service.QueueAsync(project, prepared.TaskIds.Single(), CancellationToken.None))
            .Throws<InvalidDataException>();
        await Assert.That(await File.ReadAllTextAsync(file, CancellationToken.None).ConfigureAwait(false)).IsEqualTo(legacy);
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(1);
    }

    internal static RuntimeFixture CreateRuntime(ObservedIssue source)
    {
        var proposal = new PlannerProposal([new(source.Issue.Id, source.Revision, [new("r1", "Deliver result"),]),],
            [new("task", "development", "Deliver result", "Implement result", "Project context", ["Result",], ["TDD",],
                [new("criterion", "Result is delivered", "Run verification"),], "main",
                [new(source.Issue.Id, source.Revision, "r1", ["criterion",]),], [], "Verified result"),], [], [], "One cohesive delivery");
        var runtime = new RuntimeFixture();
        runtime.Result = runtime.Result with
        {
            FinalResponse = JsonSerializer.Serialize(proposal, PlannerJsonContext.Default.PlannerProposal),
        };
        return runtime;
    }
}