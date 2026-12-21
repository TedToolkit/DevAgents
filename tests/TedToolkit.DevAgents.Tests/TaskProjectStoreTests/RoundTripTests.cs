// -----------------------------------------------------------------------
// <copyright file="RoundTripTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Issues;
using TedToolkit.DevAgents.Application.Tasks;
using TedToolkit.DevAgents.Infrastructure.Tasks;

namespace TedToolkit.DevAgents.Tests.TaskProjectStoreTests;

internal sealed class RoundTripTests
{
    /// <summary>
    /// A local preparation request is reconstructed from the persisted project document.
    /// </summary>
    [Test]
    public async Task RestoresRequestAndIsolatesProjectAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.InspectAsync(fixture.Root, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var root = Path.Combine(fixture.Root, "legacy");
        var workspace = Guid.NewGuid();
        var project = new RepositoryIdentity(RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), 42);
        var id = Guid.NewGuid();
        var store = new TaskProjectStore(root);
        var claim = await store.ClaimAsync(workspace, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var source = Source(project);
            var request = new TaskPreparation(id, [source.Reference,], "development", false, PreparationStatus.NeedsInput,
                [], [], [], null, "Clarify");
            var before = claim.Data;
            await claim.WriteAsync(before with { Preparations = [request,], IssueSnapshots = [source,], }, CancellationToken.None)
                .ConfigureAwait(false);
            await Assert.That(() => claim.WriteAsync(before, CancellationToken.None)).Throws<InvalidOperationException>();
        }

        var reopened = await new TaskProjectStore(root).ReadAsync(workspace, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(reopened.Preparations.Single().Id).IsEqualTo(id);
        await Assert.That(reopened.Revision).IsEqualTo(1);
        var separateCheckout = Path.Combine(fixture.Root, "other");
        await fixture.InspectAsync(fixture.Root, separateCheckout, CancellationToken.None).ConfigureAwait(false);
        var separate = await store.ReadAsync(Guid.NewGuid(), project, separateCheckout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(separate.Preparations.Count).IsEqualTo(0);
    }

    /// <summary>
    /// Existing preparation history migrates to the owning checkout with its identity and original document preserved.
    /// </summary>
    [Test]
    public async Task MigratesLegacyStateIntoRepositoryAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.InspectAsync(fixture.Root, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var root = Path.Combine(fixture.Root, "legacy-tasks");
        var stateId = Guid.NewGuid();
        var project = new RepositoryIdentity(RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), 42);
        var store = new TaskProjectStore(root);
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
        await Assert.That(await File.ReadAllTextAsync(local).ConfigureAwait(false)).IsEqualTo(original);
        await Assert.That(await File.ReadAllTextAsync(sourceFile).ConfigureAwait(false)).IsEqualTo(original);
        var reopened = await new TaskProjectStore(root).ReadAsync(stateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(reopened.Preparations.Single().Id).IsEqualTo(request.Id);
    }

    /// <summary>
    /// A persisted Preparing record is reported as interrupted after its operation claim is released.
    /// </summary>
    [Test]
    public async Task ObservesInterruptedClaimAndRetainsCorruptStateAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.InspectAsync(fixture.Root, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var root = Path.Combine(fixture.Root, "legacy");
        var workspace = Guid.NewGuid();
        var project = new RepositoryIdentity(RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), 42);
        var id = Guid.NewGuid();
        var store = new TaskProjectStore(root);
        var claim = await store.ClaimAsync(workspace, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var attempt = new PreparationAttempt(DateTimeOffset.UnixEpoch, RuntimeKind.Codex, "fixture", "session", "run", null,
                Targets: [new("development", new string('a', 40)),]);
            var source = Source(project);
            var request = new TaskPreparation(id, [source.Reference,], "development", false, PreparationStatus.Preparing,
                [attempt,], [], [], null, null);
            await claim.WriteAsync(claim.Data with { Preparations = [request,], IssueSnapshots = [source,], }, CancellationToken.None)
                .ConfigureAwait(false);
            var active = await store.ReadAsync(workspace, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(active.Preparations.Single().Status).IsEqualTo(PreparationStatus.Preparing);
        }

        var reopened = await store.ReadAsync(workspace, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(reopened.Preparations.Single().Status).IsEqualTo(PreparationStatus.Interrupted);
        var path = Path.Combine(fixture.Checkout, ".devagents", "tasks", "state.json");
        var original = await File.ReadAllTextAsync(path, CancellationToken.None).ConfigureAwait(false);
        var node = JsonNode.Parse(original)!;
        node["preparations"]![0]!["attempts"]![0]!["targets"] = new JsonArray() { null, };
        var corruptAttempt = node.ToJsonString();
        await File.WriteAllTextAsync(path, corruptAttempt, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => store.ReadAsync(workspace, project, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidDataException>();
        await Assert.That(await File.ReadAllTextAsync(path, CancellationToken.None).ConfigureAwait(false)).IsEqualTo(corruptAttempt);
        node = JsonNode.Parse(original)!;
        node["preparations"]![0]!["sources"] = new JsonArray();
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