// -----------------------------------------------------------------------
// <copyright file="WorkspaceManifestTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Tasks;
using TedToolkit.DevAgents.Application.Workspaces;
using TedToolkit.DevAgents.Infrastructure.Connections;
using TedToolkit.DevAgents.Infrastructure.Tasks;
using TedToolkit.DevAgents.Infrastructure.Workspaces;

namespace TedToolkit.DevAgents.Tests;

internal sealed class WorkspaceManifestTests
{
    /// <summary>Registration persists in the repository and is shared by parent and direct workspace views.</summary>
    [Test]
    public async Task RegistrationReopensWithTheSameProjectStateAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        var parent = (await fixture.Store.ReadAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false))!;
        var direct = await fixture.Store.OpenAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var project = parent.Manifest.Projects.Single();
        await Assert.That(project.Identity).IsEqualTo(identity);
        await Assert.That(project.CheckoutPath).IsEqualTo("repo");
        await Assert.That(direct.Manifest.Projects.Single().CheckoutPath).IsEqualTo(".");
        await Assert.That(direct.Manifest.Projects.Single().ProjectStateId).IsEqualTo(project.ProjectStateId);
        await Assert.That(direct.Manifest.Connections.Single().Id).IsEqualTo(project.ConnectionId);
        await Assert.That(project.ProjectStateId).IsNotEqualTo(Guid.Empty);

        var directory = Path.Combine(fixture.Checkout, ".devagents");
        var json = await File.ReadAllTextAsync(Path.Combine(directory, "project.json")).ConfigureAwait(false);
        await Assert.That(json.Contains("checkoutPath", StringComparison.Ordinal)).IsFalse();
        await Assert.That(json.Contains("lastKnown", StringComparison.Ordinal)).IsFalse();
        await Assert.That(json.Contains("issueSyncIntervalSeconds", StringComparison.Ordinal)).IsFalse();
        await Assert.That(json.Contains(fixture.Root, StringComparison.OrdinalIgnoreCase)).IsFalse();
        await Assert.That((await File.ReadAllTextAsync(Path.Combine(directory, ".gitignore")).ConfigureAwait(false)).Trim()).IsEqualTo("*");
        await Assert.That(Directory.Exists(Path.Combine(directory, "worktrees"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(fixture.Root, "devagents.workspace.json"))).IsFalse();
    }

    [Test]
    [Arguments("../outside")]
    [Arguments("a/../../outside")]
    [Arguments("C:/outside")]
    [Arguments("/outside")]
    public async Task ManifestRejectsEscapingPathsAsync(string path)
    {
        await Assert.That(() => WorkspacePaths.ValidateRelative(path)).Throws<ArgumentException>();
    }

    /// <summary>Overlapping views fence conflicting writes to the same repository.</summary>
    [Test]
    public async Task ConflictingWritePreservesExistingRegistrationAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var parent = (await fixture.Store.ReadAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false))!;
        var direct = await fixture.Store.OpenAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var changed = direct.Manifest.Projects.Single() with { TargetBranchOverride = "release", };
        await fixture.Store.WriteAsync(fixture.Checkout, direct.Manifest with { Projects = [changed,], }, direct.Revision,
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => fixture.Store.WriteAsync(fixture.Root, parent.Manifest, parent.Revision, CancellationToken.None))
            .Throws<InvalidOperationException>();
        var retained = await fixture.Store.ReadAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(retained!.Manifest.Projects.Single().TargetBranchOverride).IsEqualTo("release");
    }

    [Test]
    public async Task DuplicateProjectAndUnsupportedSchemaPreserveValidManifestAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var before = (await fixture.Store.ReadAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false))!;
        var project = before.Manifest.Projects[0];
        await Assert.That(() => fixture.Store.WriteAsync(fixture.Root, before.Manifest with { Projects = [project, project,], },
            before.Revision, CancellationToken.None)).Throws<InvalidDataException>();
        await Assert.That(() => fixture.Store.WriteAsync(fixture.Root, before.Manifest with { SchemaVersion = 2, },
            before.Revision, CancellationToken.None)).Throws<InvalidDataException>();
        var after = await fixture.Store.ReadAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(after!.Revision).IsEqualTo(before.Revision);
    }

    /// <summary>A copied repository retains its local registration even when the application Connection is unavailable.</summary>
    [Test]
    public async Task CopiedRepositoryRetainsIdentityAndUnresolvedConnectionAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        using var copy = new WorkspaceFixture();
        await copy.InspectAsync(copy.Root, copy.Checkout, CancellationToken.None).ConfigureAwait(false);
        var source = Path.Combine(fixture.Checkout, ".devagents");
        var target = Path.Combine(copy.Checkout, ".devagents");
        Directory.CreateDirectory(Path.Combine(target, "issues"));
        File.Copy(Path.Combine(source, "project.json"), Path.Combine(target, "project.json"));
        File.Copy(Path.Combine(source, ".gitignore"), Path.Combine(target, ".gitignore"));
        File.Copy(Path.Combine(source, "issues", "repository.json"), Path.Combine(target, "issues", "repository.json"));
        var original = (await fixture.Store.ReadAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false))!
            .Manifest.Projects.Single();
        var relocated = await copy.Store.OpenAsync(copy.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(relocated.Manifest.Projects.Single().ProjectStateId).IsEqualTo(original.ProjectStateId);
        await Assert.That(relocated.Manifest.Projects.Single().Identity).IsEqualTo(original.Identity);
        await Assert.That(relocated.Manifest.Projects.Single().ConnectionId).IsEqualTo(original.ConnectionId);
        await Assert.That(relocated.Manifest.Connections.Count).IsEqualTo(0);

        var catalog = new ConnectionCatalogStore(copy.CatalogPath);
        var claim = await catalog.ClaimAsync(CancellationToken.None).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var conflicting = new TedToolkit.DevAgents.Application.Connections.CatalogConnection(original.ConnectionId,
                original.Identity.Provider, original.Identity.ApiBaseUri, 99, "different", "different", Guid.NewGuid());
            await claim.WriteAsync(claim.Catalog with { Connections = [conflicting,], }, CancellationToken.None).ConfigureAwait(false);
        }

        await copy.Service.OpenAsync(copy.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(copy.Service.State.Projects.Single().Registration.ExpectedAccountId).IsEqualTo(original.ExpectedAccountId);
        await Assert.That(copy.Service.State.Projects.Single().Issues.State).IsEqualTo(IssueSyncState.Disconnected);
        await Assert.That(copy.Reads).IsEqualTo(0);
    }

    /// <summary>Legacy workspace migrations retain the original history key and converge on repeated openings.</summary>
    [Test]
    public async Task LegacyWorkspaceMigrationPreservesIdentityAndSourceAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.InspectAsync(fixture.Root, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var connection = new GitHubConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, new("https://api.github.com/"), 12, "owner");
        var identity = new RepositoryIdentity(RepositoryPlatform.GitHub, connection.ApiBaseUri, 42);
        var project = new ProjectRegistration(identity, connection.Id, 34, "owner/repo", "development", "repo", "origin", null,
            IssueIntakeRule.Default, 60);
        var legacy = new WorkspaceManifest(1, Guid.NewGuid(), [connection,], [project,]);
        var path = Path.Combine(fixture.Root, "devagents.workspace.json");
        var previous = JsonSerializer.Serialize(legacy, RepositoryLocalProjectStore.Json);
        await File.WriteAllTextAsync(path, previous).ConfigureAwait(false);

        var direct = await fixture.Store.OpenAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var parent = await fixture.Store.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(direct.Manifest.Projects.Single().ProjectStateId).IsEqualTo(legacy.WorkspaceId);
        await Assert.That(parent.Manifest.Projects.Single().ProjectStateId).IsEqualTo(legacy.WorkspaceId);
        await Assert.That(parent.Manifest.Connections.Single().Id).IsEqualTo(connection.Id);
        await Assert.That(await File.ReadAllTextAsync(path).ConfigureAwait(false)).IsEqualTo(previous);
    }

    /// <summary>Explicitly relinking the same verified repository keeps its local task state and recoverable source.</summary>
    [Test]
    public async Task RelinkRetainsTaskHistoryAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        var registered = fixture.Service.State.Projects.Single();
        var registration = registered.Registration;
        var source = registered.Issues.Issues.Single();
        var taskStore = new TaskProjectStore(Path.Combine(fixture.Root, "legacy"));
        var claim = await taskStore.ClaimAsync(registration.ProjectStateId, identity, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        var request = new TaskPreparation(Guid.NewGuid(), [source.Reference,], "main", false, PreparationStatus.NeedsInput,
            [], [], [], null, "Clarify");
        await using (claim.ConfigureAwait(false))
        {
            await claim.WriteAsync(claim.Data with { Preparations = [request,], IssueSnapshots = [source,], }, CancellationToken.None)
                .ConfigureAwait(false);
        }

        var replacement = Path.Combine(fixture.Root, "replacement");
        Directory.CreateDirectory(replacement);
        await fixture.Service.RegisterAsync(replacement, "origin", registration.ConnectionId, true, CancellationToken.None)
            .ConfigureAwait(false);
        var current = fixture.Service.State.Projects.Single().Registration;
        await Assert.That(current.ProjectStateId).IsEqualTo(registration.ProjectStateId);
        await Assert.That(current.CheckoutPath).IsEqualTo("replacement");
        var restored = await taskStore.ReadAsync(current.ProjectStateId, identity, replacement, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(restored.Preparations.Single().Id).IsEqualTo(request.Id);
        await Assert.That(File.Exists(Path.Combine(fixture.Checkout, ".devagents", "tasks", "state.json"))).IsTrue();
    }
}