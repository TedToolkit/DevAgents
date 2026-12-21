// -----------------------------------------------------------------------
// <copyright file="WorkspaceManifestTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Workspaces;
using TedToolkit.DevAgents.Infrastructure.Workspaces;

namespace TedToolkit.DevAgents.Tests;

internal sealed class WorkspaceManifestTests
{
    [Test]
    public async Task ManifestReopensAndRetainsRelativeIdentityAsync()
    {
        using var folder = new TemporaryWorkspace();
        var store = new WorkspaceManifestStore();
        var connection = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), 12, "owner");
        var identity = new RepositoryIdentity(RepositoryPlatform.GitHub, connection.ApiBaseUri, 42);
        Directory.CreateDirectory(Path.Combine(folder.Root, "repo"));
        var project = new ProjectRegistration(identity, connection.Id, 34, "owner/repo", "development", "repo", "origin", null,
            IssueIntakeRule.Default, 60);
        var manifest = new WorkspaceManifest(1, Guid.NewGuid(), [project,], [connection,]);
        var written = await store.WriteAsync(folder.Root, manifest, null, CancellationToken.None).ConfigureAwait(false);
        var reopened = await store.ReadAsync(folder.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(reopened!.Revision).IsEqualTo(written.Revision);
        await Assert.That(reopened.Manifest.Projects[0].Identity).IsEqualTo(identity);
        await Assert.That(reopened.Manifest.Projects[0].CheckoutPath).IsEqualTo("repo");
        await Assert.That(reopened.Manifest.Connections![0].AccountId).IsEqualTo(12);
        var json = await File.ReadAllTextAsync(Path.Combine(folder.Root, "devagents.workspace.json")).ConfigureAwait(false);
        await Assert.That(json.Contains("checkoutPath", StringComparison.Ordinal)).IsTrue();
        await Assert.That(json.Contains(folder.Root, StringComparison.OrdinalIgnoreCase)).IsFalse();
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

    [Test]
    public async Task ConflictingWritePreservesExistingManifestAsync()
    {
        using var folder = new TemporaryWorkspace();
        var store = new WorkspaceManifestStore();
        var first = new WorkspaceManifest(1, Guid.NewGuid(), [], []);
        var saved = await store.WriteAsync(folder.Root, first, null, CancellationToken.None).ConfigureAwait(false);
        var changed = first with { WorkspaceId = Guid.NewGuid(), };
        await store.WriteAsync(folder.Root, changed, saved.Revision, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => store.WriteAsync(folder.Root, first, saved.Revision, CancellationToken.None))
            .Throws<InvalidOperationException>();
        var retained = await store.ReadAsync(folder.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(retained!.Manifest.WorkspaceId).IsEqualTo(changed.WorkspaceId);
    }

    [Test]
    public async Task DuplicateProjectAndUnsupportedSchemaPreserveValidManifestAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var store = new WorkspaceManifestStore();
        var before = (await store.ReadAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false))!;
        var project = before.Manifest.Projects[0];
        await Assert.That(() => store.WriteAsync(fixture.Root, before.Manifest with { Projects = [project, project,], },
            before.Revision, CancellationToken.None)).Throws<InvalidDataException>();
        await Assert.That(() => store.WriteAsync(fixture.Root, before.Manifest with { SchemaVersion = 3, },
            before.Revision, CancellationToken.None)).Throws<InvalidDataException>();
        var after = await store.ReadAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(after!.Revision).IsEqualTo(before.Revision);
    }

    [Test]
    public async Task CopiedManifestReopensWithTheSameRelativeRegistrationAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        using var copy = new TemporaryWorkspace();
        Directory.CreateDirectory(Path.Combine(copy.Root, "repo"));
        File.Copy(Path.Combine(fixture.Root, "devagents.workspace.json"), Path.Combine(copy.Root, "devagents.workspace.json"));
        var store = new WorkspaceManifestStore();
        var original = await store.ReadAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        var relocated = await store.ReadAsync(copy.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(relocated!.Manifest.WorkspaceId).IsEqualTo(original!.Manifest.WorkspaceId);
        await Assert.That(relocated.Manifest.Projects[0].Identity).IsEqualTo(original.Manifest.Projects[0].Identity);
        await Assert.That(relocated.Manifest.Projects[0].CheckoutPath).IsEqualTo("repo");
    }

    [Test]
    public async Task ManifestSupportsSelfManagedGitLabAndRejectsProviderMismatchesAsync()
    {
        using var folder = new TemporaryWorkspace();
        var store = new WorkspaceManifestStore();
        var githubConnection = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, new Uri("https://api.github.com/"),
            12, "owner");
        var gitlabConnection = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitLab,
            new Uri("http://192.168.1.10:8080/gitlab/api/v4/"), 25, "intranet-user");
        var githubProject = new ProjectRegistration(new RepositoryIdentity(RepositoryPlatform.GitHub, githubConnection.ApiBaseUri, 42),
            githubConnection.Id, 34, "owner/repo", "development", "gh-repo", "origin", null, IssueIntakeRule.Default, 60);
        var gitlabProject = new ProjectRegistration(new RepositoryIdentity(RepositoryPlatform.GitLab, gitlabConnection.ApiBaseUri, 77),
            gitlabConnection.Id, 99, "group/sub/repo", "main", "gl-repo", "origin", null, IssueIntakeRule.Default, 60);

        Directory.CreateDirectory(Path.Combine(folder.Root, "gh-repo"));
        Directory.CreateDirectory(Path.Combine(folder.Root, "gl-repo"));
        var manifest = new WorkspaceManifest(1, Guid.NewGuid(), [githubProject, gitlabProject,], [githubConnection, gitlabConnection,]);
        var written = await store.WriteAsync(folder.Root, manifest, null, CancellationToken.None).ConfigureAwait(false);
        var reopened = await store.ReadAsync(folder.Root, CancellationToken.None).ConfigureAwait(false);

        await Assert.That(reopened!.Revision).IsEqualTo(written.Revision);
        await Assert.That(reopened.Manifest.Projects.Count).IsEqualTo(2);
        await Assert.That(reopened.Manifest.Projects[1].Identity.Provider).IsEqualTo(RepositoryPlatform.GitLab);
        await Assert.That(reopened.Manifest.Projects[1].LastKnownFullName).IsEqualTo("group/sub/repo");

        var mismatched = manifest with
        {
            Projects = [githubProject, gitlabProject with { ConnectionId = githubConnection.Id, },],
        };
        await Assert.That(() => store.WriteAsync(folder.Root, mismatched, written.Revision, CancellationToken.None))
            .Throws<InvalidDataException>();

        var invalidEndpoint = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitLab,
            new Uri("http://192.168.1.10:8080/gitlab/"), 25, "intranet-user");
        await Assert.That(() => store.WriteAsync(folder.Root, manifest with { Connections = [invalidEndpoint,], Projects = [], },
            written.Revision, CancellationToken.None)).Throws<InvalidDataException>();
    }

    private sealed class TemporaryWorkspace : IDisposable
    {
        public TemporaryWorkspace()
        {
            Directory.CreateDirectory(Root);
        }

        public string Root { get; } = Path.Combine(Path.GetTempPath(), $"devagents-workspace-{Guid.NewGuid():N}");

        public void Dispose()
        {
            Directory.Delete(Root, true);
        }
    }
}