// -----------------------------------------------------------------------
// <copyright file="WorkspaceManifestTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Workspaces;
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
    }

    [Test]
    public async Task ManifestSupportsSelfManagedGitLabAndRejectsProviderMismatchesAsync()
    {
        using var fixture = new WorkspaceFixture();
        fixture.DiscoveredCheckouts = [new("gh-repo", []), new("gl-repo", []),];
        var store = fixture.Store;
        var githubConnection = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, new("https://api.github.com/"),
            12, "owner");
        var gitlabConnection = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitLab,
            new("http://192.168.1.10:8080/gitlab/api/v4/"), 25, "intranet-user");
        var githubProject = new ProjectRegistration(new(RepositoryPlatform.GitHub, githubConnection.ApiBaseUri, 42),
            githubConnection.Id, 34, "owner/repo", "development", "gh-repo", "origin", null, IssueIntakeRule.Default, 60);
        var gitlabProject = new ProjectRegistration(new(RepositoryPlatform.GitLab, gitlabConnection.ApiBaseUri, 77),
            gitlabConnection.Id, 99, "group/sub/repo", "main", "gl-repo", "origin", null, IssueIntakeRule.Default, 60);

        var initial = await store.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        var manifest = initial.Manifest with
        {
            Connections = [githubConnection, gitlabConnection,],
            Projects = [githubProject, gitlabProject,],
        };
        var written = await store.WriteAsync(fixture.Root, manifest, initial.Revision, CancellationToken.None).ConfigureAwait(false);
        var reopened = await store.ReadAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(reopened!.Revision).IsEqualTo(written.Revision);
        await Assert.That(reopened.Manifest.Projects.Count).IsEqualTo(2);
        var reopenedGitLab = reopened.Manifest.Projects.Single(item => item.Identity.Provider == RepositoryPlatform.GitLab);
        await Assert.That(reopenedGitLab.LastKnownFullName).IsEqualTo("group/sub/repo");

        var mismatched = manifest with
        {
            Projects = [githubProject, gitlabProject with { ConnectionId = githubConnection.Id, },],
        };
        await Assert.That(() => store.WriteAsync(fixture.Root, mismatched, written.Revision, CancellationToken.None))
            .Throws<InvalidDataException>();

        var invalid = gitlabConnection with { ApiBaseUri = new("http://192.168.1.10:8080/gitlab/"), };
        await Assert.That(() => store.WriteAsync(fixture.Root, manifest with { Connections = [invalid,], Projects = [], },
            written.Revision, CancellationToken.None)).Throws<InvalidDataException>();
    }

    /// <summary>Legacy workspace migrations retain the original history key and converge on repeated openings.</summary>
    [Test]
    public async Task LegacyWorkspaceMigrationPreservesIdentityAndSourceAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.InspectAsync(fixture.Root, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var connection = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, new("https://api.github.com/"), 12, "owner");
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
}