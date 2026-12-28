// -----------------------------------------------------------------------
// <copyright file="ClarifyAsyncTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests.TaskPreparationServiceTests;

internal sealed class ClarifyAsyncTests
{
    /// <summary>Resumes the exact preparation with owner guidance and preserves its frozen requirements and receipt history.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task ClarificationResumesSameRequestAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = PrepareAsyncTests.CreateRuntime(source);
        var response = runtimeFixture.Result.FinalResponse;
        var unresolved = new PlannerProposal([new(source.Issue.Id, source.Revision, [new("r1", "Deliver result"),]),], [], [],
            [new(source.Issue.Id, source.Revision, "r1", "Which result?"),], "Missing input");
        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = JsonSerializer.Serialize(unresolved, PlannerJsonContext.Default.PlannerProposal),
        };
        using var runtime = runtimeFixture.CreateService();
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var service = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
        var initial = await service.PrepareAsync(project, [source.Reference,], true, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(initial.Status).IsEqualTo(PreparationStatus.NeedsInput);
        using var legacyAttempt = JsonDocument.Parse(JsonSerializer.Serialize(initial.Attempts.Single(),
            PlannerJsonContext.Default.PreparationAttempt));
        await Assert.That(legacyAttempt.RootElement.TryGetProperty("clarifications", out _)).IsFalse();
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var scope = new ChatContext(fixture.Service.State.Manifest!.WorkspaceId, project, PreparationId: initial.Id);
        var messageId = Guid.NewGuid();
        const string guidance = "Use the committed result and verify its behavior.";
        await Assert.That(() => service.ClarifyAsync(scope, messageId, "test-token", CancellationToken.None))
            .Throws<InvalidDataException>();
        var frozen = (await store.ReadAsync(projectStateId, project, fixture.Checkout,
            CancellationToken.None).ConfigureAwait(false))
            .Inventories.Single().Requirements.Single();
        var template = JsonSerializer.Deserialize(response!, PlannerJsonContext.Default.PlannerProposal)!;
        var delivery = template.Tasks.Single();
        var resolved = template with
        {
            Inventories = [new(source.Issue.Id, source.Revision, [frozen,]),],
            Tasks = [delivery with { Coverage = [delivery.Coverage.Single() with { RequirementKey = frozen.Id, },], },],
        };
        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = JsonSerializer.Serialize(resolved, PlannerJsonContext.Default.PlannerProposal),
        };
        var clarified = await service.ClarifyAsync(scope, messageId, guidance, CancellationToken.None).ConfigureAwait(false);
        var repeated = await service.ClarifyAsync(scope, messageId, guidance, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(clarified.Id).IsEqualTo(initial.Id);
        await Assert.That(clarified.Diagnostic).IsNull();
        await Assert.That(clarified.Status).IsEqualTo(PreparationStatus.Prepared);
        await Assert.That(clarified.Clarifications!.Single().MessageId).IsEqualTo(messageId);
        await Assert.That(clarified.Clarifications!.Single().Questions.Single().Question).IsEqualTo("Which result?");
        await Assert.That(clarified.Attempts[^1].Clarifications!.Single().MessageId).IsEqualTo(messageId);
        await Assert.That(runtimeFixture.LastRequest!.Prompt).Contains(guidance);
        await Assert.That(repeated.TaskIds.Single()).IsEqualTo(clarified.TaskIds.Single());
        await Assert.That(repeated.Receipts!.Count).IsEqualTo(2);
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(2);
        await Assert.That((await store.ReadAsync(projectStateId, project, fixture.Checkout,
            CancellationToken.None).ConfigureAwait(false))
            .Inventories.Single().Requirements.Single()).IsEqualTo(frozen);
        var file = Path.Combine(fixture.Checkout, ".devagents", "tasks", "preparations", $"prep-{clarified.Id:N}.json");
        var node = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(file, CancellationToken.None).ConfigureAwait(false))!;
        node["clarifications"]![0]!["guidance"] = "changed";
        await File.WriteAllTextAsync(file, node.ToJsonString(), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => store.ReadAsync(projectStateId, project, fixture.Checkout,
            CancellationToken.None)).Throws<InvalidDataException>();
    }

    /// <summary>Records a safe failure without persisting a Planner response containing a host credential.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task CredentialInPlannerResponseIsRejectedAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = PrepareAsyncTests.CreateRuntime(source);
        var unresolved = new PlannerProposal([new(source.Issue.Id, source.Revision, [new("r1", "Deliver result"),]),], [], [],
            [new(source.Issue.Id, source.Revision, "r1", "Which result?"),], "Missing input");
        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = JsonSerializer.Serialize(unresolved, PlannerJsonContext.Default.PlannerProposal),
        };
        using var runtime = runtimeFixture.CreateService();
        var path = Path.Combine(fixture.Root, "task-state");
        var store = new FileTaskRepository(path);
        var service = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
        var initial = await service.PrepareAsync(project, [source.Reference,], false, CancellationToken.None).ConfigureAwait(false);
        var scope = new ChatContext(fixture.Service.State.Manifest!.WorkspaceId, project, PreparationId: initial.Id);
        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = JsonSerializer.Serialize(unresolved with { Rationale = "test-token", },
                PlannerJsonContext.Default.PlannerProposal),
        };
        var failed = await service.ClarifyAsync(scope, Guid.NewGuid(), "Clarify result", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(failed.Status).IsEqualTo(PreparationStatus.Failed);
        await Assert.That(failed.Diagnostic).IsEqualTo("Chat content contains a host credential.");
        await Assert.That(failed.Attempts.Count).IsEqualTo(1);
        var file = Path.Combine(fixture.Checkout, ".devagents", "tasks", "preparations", $"prep-{failed.Id:N}.json");
        await Assert.That((await File.ReadAllTextAsync(file, CancellationToken.None).ConfigureAwait(false)).Contains("test-token",
            StringComparison.Ordinal)).IsFalse();
    }
}