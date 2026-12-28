// -----------------------------------------------------------------------
// <copyright file="RoundTripTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests.FileTaskRepositoryTests;

internal sealed class RoundTripTests
{
    /// <summary>
    /// A local preparation request is reconstructed from the persisted project document.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task RestoresRequestAndIsolatesProjectAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var root = Path.Combine(fixture.Root, "legacy");
        var workspace = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var id = Guid.NewGuid();
        var store = new FileTaskRepository(root);
        var claim = await store.BeginUnitOfWorkAsync(workspace, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var source = Source(project);
            var request = new TaskPreparation(id, [source.Reference,], "development", false, PreparationStatus.NeedsInput,
                [], [], [], null, "Clarify");
            var before = claim.Data;
            await claim.CommitAsync(before with { Preparations = [request,], IssueSnapshots = [source,], }, CancellationToken.None)
                .ConfigureAwait(false);
            await Assert.That(() => claim.CommitAsync(before, CancellationToken.None)).Throws<InvalidOperationException>();
        }

        var reopened = await new FileTaskRepository(root).ReadAsync(workspace, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(reopened.Preparations.Single().Id).IsEqualTo(id);
        await Assert.That(reopened.Revision).IsEqualTo(1);
        using var other = new WorkspaceFixture();
        var otherProject = await other.RegisterAsync().ConfigureAwait(false);
        var otherStateId = other.Service.State.Projects.Single().Registration.ProjectStateId;
        var separate = await store.ReadAsync(otherStateId, otherProject, other.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(separate.Preparations.Count).IsEqualTo(0);
    }

    /// <summary>
    /// Existing preparation history migrates to the owning checkout with its identity and original document preserved.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task MigratesLegacyStateIntoRepositoryAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var root = Path.Combine(fixture.Root, "legacy-tasks");
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var store = new FileTaskRepository(root);
        var source = Source(project);
        var request = new TaskPreparation(Guid.NewGuid(), [source.Reference,], "development", false, PreparationStatus.NeedsInput,
            [], [], [], null, "Clarify");
        var legacy = TaskProjectData.Empty(stateId, project) with { Revision = 1, Preparations = [request,], IssueSnapshots = [source,], };
        var identity = FormattableString.Invariant($"{project.Provider}|{project.ApiBaseUri.AbsoluteUri}|{project.RepositoryId}");
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        var sourceFile = Path.Combine(root, stateId.ToString("N"), key + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(sourceFile)!);
        await File.WriteAllTextAsync(sourceFile, JsonSerializer.Serialize(legacy, TaskProjectJsonContext.Default.TaskProjectData))
            .ConfigureAwait(false);
        var original = await File.ReadAllTextAsync(sourceFile).ConfigureAwait(false);
        var migrated = await store.ReadAsync(stateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(migrated.Preparations.Single().Id).IsEqualTo(request.Id);
        await Assert.That(migrated.WorkspaceId).IsEqualTo(stateId);
        await Assert.That(migrated.Revision).IsEqualTo(1);
        var local = Path.Combine(fixture.Checkout, ".devagents", "tasks", "state.json");
        await Assert.That(File.Exists(local)).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(local + ".v3").ConfigureAwait(false)).IsEqualTo(original);
        await Assert.That(File.Exists(Path.Combine(fixture.Checkout, ".devagents", "tasks", "index.json"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(fixture.Checkout, ".devagents", "tasks", "preparations",
            $"prep-{request.Id:N}.json"))).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(sourceFile).ConfigureAwait(false)).IsEqualTo(original);
        var reopened = await new FileTaskRepository(root).ReadAsync(stateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(reopened.Preparations.Single().Id).IsEqualTo(request.Id);
    }

    /// <summary>
    /// A persisted Preparing record is reported as interrupted after its operation claim is released.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task ObservesInterruptedClaimAndRetainsCorruptStateAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var root = Path.Combine(fixture.Root, "legacy");
        var workspace = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var id = Guid.NewGuid();
        var store = new FileTaskRepository(root);
        var claim = await store.BeginUnitOfWorkAsync(workspace, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var attempt = new PreparationAttempt(DateTimeOffset.UnixEpoch, RuntimeKind.Codex, "fixture", "session", "run", null,
                Targets: [new("development", new string('a', 40)),]);
            var source = Source(project);
            var request = new TaskPreparation(id, [source.Reference,], "development", false, PreparationStatus.Preparing,
                [attempt,], [], [], null, null);
            await claim.CommitAsync(claim.Data with { Preparations = [request,], IssueSnapshots = [source,], }, CancellationToken.None)
                .ConfigureAwait(false);
            var active = await store.ReadAsync(workspace, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(active.Preparations.Single().Status).IsEqualTo(PreparationStatus.Preparing);
        }

        var reopened = await store.ReadAsync(workspace, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(reopened.Preparations.Single().Status).IsEqualTo(PreparationStatus.Interrupted);
        var path = Path.Combine(fixture.Checkout, ".devagents", "tasks", "preparations", $"prep-{id:N}.json");
        var original = await File.ReadAllTextAsync(path, CancellationToken.None).ConfigureAwait(false);
        var node = JsonNode.Parse(original)!;
        node["attempts"]![0]!["targets"] = new JsonArray() { null, };
        var corruptAttempt = node.ToJsonString();
        await File.WriteAllTextAsync(path, corruptAttempt, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => store.ReadAsync(workspace, project, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidDataException>();
        await Assert.That(await File.ReadAllTextAsync(path, CancellationToken.None).ConfigureAwait(false)).IsEqualTo(corruptAttempt);
        node = JsonNode.Parse(original)!;
        node["sources"] = new JsonArray();
        var invalid = node.ToJsonString();
        await File.WriteAllTextAsync(path, invalid, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => store.ReadAsync(workspace, project, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidDataException>();
        await Assert.That(await File.ReadAllTextAsync(path, CancellationToken.None).ConfigureAwait(false)).IsEqualTo(invalid);
        await File.WriteAllTextAsync(path, "{broken", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => store.ReadAsync(workspace, project, fixture.Checkout, CancellationToken.None))
            .Throws<System.Text.Json.JsonException>();
        await Assert.That(await File.ReadAllTextAsync(path, CancellationToken.None).ConfigureAwait(false)).IsEqualTo("{broken");
    }

    private static ObservedIssue Source(RepositoryIdentity project)
    {
        var issue = new NativeIssue(1, 1, "Fixture", "Original Markdown", new Uri("https://github.com/owner/repo/issues/1"),
            "open", null, [], [], null, DateTimeOffset.UnixEpoch);
        return new(issue, IssueIntake.Revision(issue, project.RepositoryId), true);
    }
}