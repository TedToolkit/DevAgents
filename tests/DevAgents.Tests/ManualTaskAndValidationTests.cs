// -----------------------------------------------------------------------
// <copyright file="ManualTaskAndValidationTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Desktop.ViewModels;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests;

internal sealed class ManualTaskAndValidationTests
{
    [Test]
    public async Task ManualDraftTaskPersistsShardedRejectsQueueUntilCompleteAndQueuesAfterValidationAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var service = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);

        var created = await service.CreateManualTaskAsync(
            fixture.Root,
            stateId,
            project,
            new TaskCreateRequest("Manual draft task", "Development", "", "", [], [], [], "main", ""),
            CancellationToken.None).ConfigureAwait(false);

        await Assert.That(created.Id).IsEqualTo(1);
        await Assert.That(created.Current.IsManual).IsTrue();
        await Assert.That(created.Current.ConfirmationItems).IsNotNull();
        await Assert.That(created.Current.ConfirmationItems!.Any(item => item.AffectedArea == "Objective")).IsTrue();

        var itemFile = Path.Combine(fixture.Checkout, ".devagents", "tasks", "items", "task-1.json");
        await Assert.That(File.Exists(itemFile)).IsTrue();

        await Assert.That(() => service.QueueAsync(project, created.Id, CancellationToken.None))
            .Throws<InvalidOperationException>();

        await service.EditDefinitionAsync(
            fixture.Root,
            stateId,
            project,
            created.Id,
            created.Current.Revision,
            new TaskDefinitionEdit(
                "Manual complete task",
                "Implement manual feature",
                "Manual feature context",
                ["Update target module",],
                ["Keep existing API stable",],
                [new("AC-1", "Feature works as expected", "Unit test passes", TaskCriterionKind.Outcome),],
                "Updated module and tests",
                ClearConfirmationItems: true,
                TargetBranch: "main"),
            CancellationToken.None).ConfigureAwait(false);

        var view = await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        var updated = view.Tasks.Single().Task;
        await Assert.That(updated.Current.ConfirmationItems).IsNull();

        await service.QueueAsync(project, created.Id, CancellationToken.None).ConfigureAwait(false);
        var queued = (await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single();
        await Assert.That(queued.Status).IsEqualTo(PreparedTaskStatus.Ready);
    }

    [Test]
    public async Task AgentRoleAssignmentSelectsExplicitHealthyProviderWithoutGlobalDefaultAsync()
    {
        var baseSnapshot = RuntimeFixture.Available();
        var exhaustedCodex = baseSnapshot with
        {
            Runtime = RuntimeKind.Codex,
            AccountName = "dev@example.com",
            ProfileId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            IsRegistered = true,
            Usage = baseSnapshot.Usage with { State = ObservationState.Current, OrdinaryUsageAllowed = false, },
        };
        var healthyGemini = baseSnapshot with
        {
            Runtime = RuntimeKind.Gemini,
            AccountName = "dev@example.com",
            ProfileId = Guid.Parse("22222222-2222-2222-2222-222222222222"),
            IsRegistered = true,
            Usage = baseSnapshot.Usage with { State = ObservationState.Current, OrdinaryUsageAllowed = true, },
            Models =
            [
                new("gemini-2.5-pro", "Gemini 2.5 Pro", ["low", "medium", "high",], "medium", true),
            ],
        };

        var vm = new AgentRoleAssignmentViewModel(AgentRole.Prepare, () => { });
        vm.Load([exhaustedCodex, healthyGemini,], null, null, canInherit: false, isControlEnabled: true);

        await Assert.That(vm.ProfileOptions.Count).IsEqualTo(2);
        await Assert.That(vm.ProfileOptions[0].IsExhausted).IsTrue();
        await Assert.That(vm.SelectedProfileIndex).IsEqualTo(1);
        await Assert.That(vm.ModelOptions.Any(item => item.ModelId is null)).IsFalse();
        await Assert.That(vm.EffortOptions.Any(item => item.Effort is null)).IsFalse();

        var assignment = vm.ToOverride();
        await Assert.That(assignment).IsNotNull();
        await Assert.That(assignment!.Runtime).IsEqualTo(RuntimeKind.Gemini);
        await Assert.That(assignment.ModelId).IsEqualTo("gemini-2.5-pro");
        await Assert.That(assignment.ReasoningEffort).IsEqualTo("medium");
    }
}