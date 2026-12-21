// -----------------------------------------------------------------------
// <copyright file="WorkspaceManifestTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using TedToolkit.DevAgents.Application.Chat;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Tasks;
using TedToolkit.DevAgents.Application.Workspaces;
using TedToolkit.DevAgents.Infrastructure.Chat;
using TedToolkit.DevAgents.Infrastructure.Connections;
using TedToolkit.DevAgents.Infrastructure.Issues;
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

    /// <summary>GitHub and a self-managed GitLab checkout can share a folder view while retaining independent compatible bindings.</summary>
    [Test]
    public async Task SelfManagedGitLabRegistrationRejectsProviderMismatchAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.InspectAsync(fixture.Root, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var gitlabCheckout = Path.Combine(fixture.Root, "gitlab");
        Directory.CreateDirectory(gitlabCheckout);
        await fixture.InspectAsync(fixture.Root, gitlabCheckout, CancellationToken.None).ConfigureAwait(false);
        var github = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, new("https://api.github.com/"), 12, "owner");
        var gitlab = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitLab,
            new("http://192.168.1.10:8080/gitlab/api/v4/"), 25, "intranet-user");
        var githubProject = new ProjectRegistration(new(RepositoryPlatform.GitHub, github.ApiBaseUri, 42),
            github.Id, 34, "owner/repo", "development", "repo", "origin", null, IssueIntakeRule.Default, 60);
        var gitlabProject = new ProjectRegistration(new(RepositoryPlatform.GitLab, gitlab.ApiBaseUri, 77),
            gitlab.Id, 99, "group/sub/repo", "main", "gitlab", "origin", null, IssueIntakeRule.Default, 60);
        var initial = await fixture.Store.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        var written = await fixture.Store.WriteAsync(fixture.Root,
            initial.Manifest with { Connections = [github, gitlab,], Projects = [githubProject, gitlabProject,], },
            initial.Revision, CancellationToken.None).ConfigureAwait(false);
        var direct = await fixture.Store.OpenAsync(gitlabCheckout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(direct.Manifest.Projects.Single().Identity).IsEqualTo(gitlabProject.Identity);
        await Assert.That(File.Exists(Path.Combine(gitlabCheckout, ".devagents", "project.json"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(fixture.Root, "devagents.workspace.json"))).IsFalse();
        var mismatch = gitlabProject with { ConnectionId = github.Id, };
        await Assert.That(() => fixture.Store.WriteAsync(fixture.Root,
            written.Manifest with { Projects = [githubProject, mismatch,], }, written.Revision, CancellationToken.None))
            .Throws<InvalidOperationException>();
        var invalid = gitlab with { ApiBaseUri = new("http://192.168.1.10:8080/gitlab/"), };
        await Assert.That(() => fixture.Store.WriteAsync(fixture.Root,
            written.Manifest with { Connections = [github, invalid,], }, written.Revision, CancellationToken.None))
            .Throws<InvalidDataException>();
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
        await copy.Service.ConnectAsync("replacement-token", true, null, CancellationToken.None).ConfigureAwait(false);
        var compatible = copy.Service.State.Connections.Single(item => item.Connection.AccountId == 7).Connection;
        await copy.Service.UpdateSettingsAsync(copy.Service.State.Projects.Single().Registration with { ConnectionId = compatible.Id, },
            CancellationToken.None).ConfigureAwait(false);
        await copy.Service.RefreshAsync(original.Identity, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(copy.Service.State.Projects.Single().Registration.ConnectionId).IsEqualTo(compatible.Id);
        await Assert.That(copy.Service.State.Projects.Single().Issues.State).IsEqualTo(IssueSyncState.Fresh);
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
            .Throws<InvalidOperationException>();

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
        var connection = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, new("https://api.github.com/"), 12, "owner")
        { CredentialId = Guid.NewGuid(), };
        var unrelated = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, connection.ApiBaseUri, 88, "unrelated");
        var identity = new RepositoryIdentity(RepositoryPlatform.GitHub, connection.ApiBaseUri, 42);
        var project = new ProjectRegistration(identity, connection.Id, 34, "owner/repo", "development", "repo", "origin", null,
            IssueIntakeRule.Default, 60);
        var legacy = new WorkspaceManifest(1, Guid.NewGuid(), [connection, unrelated,], [project,]);
        var path = Path.Combine(fixture.Root, "devagents.workspace.json");
        var previous = JsonSerializer.Serialize(legacy, RepositoryLocalProjectStore.Json);
        await File.WriteAllTextAsync(path, previous).ConfigureAwait(false);

        var direct = await fixture.Store.OpenAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var parent = await fixture.Store.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(direct.Manifest.Projects.Single().ProjectStateId).IsEqualTo(legacy.WorkspaceId);
        await Assert.That(direct.Manifest.Connections.Single().Id).IsEqualTo(connection.Id);
        await Assert.That(direct.Manifest.Connections.Single().CredentialId).IsEqualTo(connection.Id);
        await Assert.That(parent.Manifest.Projects.Single().ProjectStateId).IsEqualTo(legacy.WorkspaceId);
        await Assert.That(parent.Manifest.Connections.Count).IsEqualTo(2);
        await Assert.That(await File.ReadAllTextAsync(path).ConfigureAwait(false)).IsEqualTo(previous);
    }

    /// <summary>Explicitly relinking the same verified repository keeps its local object and conversation history.</summary>
    [Test]
    public async Task RelinkRetainsProjectObjectAndConversationHistoryAsync()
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

        var originalEvidence = "{\"schemaVersion\":2}\r\n"u8.ToArray();
        var backupPath = Path.Combine(fixture.Checkout, ".devagents", "tasks", "state.json.v2");
        await File.WriteAllBytesAsync(backupPath, originalEvidence, CancellationToken.None).ConfigureAwait(false);

        var issueStore = new ManagedProjectStore();
        var issueClaim = await issueStore.ClaimAsync(registration.ProjectStateId, identity, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (issueClaim.ConfigureAwait(false))
        {
            var data = issueClaim.Data.ObserveIssues([source,]).ObserveReview(17, 12, new("https://github.com/owner/repo/pull/12"),
                "candidate");
            await issueClaim.WriteAsync(data, CancellationToken.None).ConfigureAwait(false);
        }

        var chatStore = new ChatProjectStore(Path.Combine(fixture.Root, "legacy-chat"));
        var chatClaim = await chatStore.ClaimProjectAsync(registration.ProjectStateId, identity, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        var message = new ScopedChatMessage(new(registration.ProjectStateId, identity, IssueId: 1),
            new(Guid.NewGuid(), DateTimeOffset.UnixEpoch, "Owner", "Clarify #1"));
        await using (chatClaim.ConfigureAwait(false))
        {
            await chatClaim.WriteAsync(chatClaim.Data with { Messages = [message,], }, CancellationToken.None).ConfigureAwait(false);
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
        var copiedEvidence = await File.ReadAllBytesAsync(Path.Combine(replacement, ".devagents", "tasks", "state.json.v2"),
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(copiedEvidence.SequenceEqual(originalEvidence)).IsTrue();
        var restoredIssues = await issueStore.ClaimAsync(current.ProjectStateId, identity, replacement, CancellationToken.None)
            .ConfigureAwait(false);
        await using (restoredIssues.ConfigureAwait(false))
        {
            await Assert.That(restoredIssues.Data.Issues.Single().Reference).IsEqualTo("#1");
            await Assert.That(restoredIssues.Data.Reviews.Single().Reference).IsEqualTo("!1");
            await Assert.That(restoredIssues.Data.LastIssueId).IsEqualTo(1);
            await Assert.That(restoredIssues.Data.LastReviewId).IsEqualTo(1);
        }

        var restoredChat = await chatStore.ReadProjectAsync(current.ProjectStateId, identity, replacement, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(restoredChat.Messages.Single()).IsEqualTo(message);
        await Assert.That(() => taskStore.ClaimAsync(registration.ProjectStateId, identity, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(() => issueStore.ClaimAsync(registration.ProjectStateId, identity, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(() => chatStore.ClaimProjectAsync(registration.ProjectStateId, identity, fixture.Checkout,
            CancellationToken.None))
            .Throws<InvalidOperationException>();
    }

    /// <summary>Reopening resumes the durable relink intent before or after retirement of the prior checkout.</summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task InterruptedRelinkRecoversOneActiveRegistrationAsync(bool sourceRetired)
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        var previous = fixture.Service.State.Projects.Single().Registration;
        var replacement = Path.Combine(fixture.Root, "replacement");
        Directory.CreateDirectory(replacement);
        await fixture.InspectAsync(fixture.Root, replacement, CancellationToken.None).ConfigureAwait(false);
        var receipt = await fixture.Relinks.BeginAsync(fixture.Checkout, replacement, previous with { CheckoutPath = "replacement", },
            CancellationToken.None).ConfigureAwait(false);
        await RepositoryLocalProjectStore.WriteAsync(replacement, previous with { CheckoutPath = "replacement", }, CancellationToken.None)
            .ConfigureAwait(false);
        var destinationConfiguration = (await RepositoryLocalProjectStore.ReadConfigurationAsync(replacement, CancellationToken.None)
            .ConfigureAwait(false))!;
        await RepositoryLocalProjectStore.WriteAsync(Path.Combine(replacement, ".devagents", "project.json"),
            destinationConfiguration with { Removed = true, RelinkSource = receipt.Source, }, CancellationToken.None)
            .ConfigureAwait(false);
        if (sourceRetired)
        {
            var sourceConfiguration = (await RepositoryLocalProjectStore.ReadConfigurationAsync(fixture.Checkout, CancellationToken.None)
                .ConfigureAwait(false))!;
            await RepositoryLocalProjectStore.WriteAsync(Path.Combine(fixture.Checkout, ".devagents", "project.json"),
                sourceConfiguration with { Removed = true, RelinkDestination = receipt.Destination, }, CancellationToken.None)
                .ConfigureAwait(false);
        }

        var previousView = await fixture.Store.OpenAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(previousView.Manifest.Projects.Count).IsEqualTo(0);
        var reopened = await fixture.Store.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(reopened.Manifest.Projects.Single().Identity).IsEqualTo(identity);
        await Assert.That(reopened.Manifest.Projects.Single().CheckoutPath).IsEqualTo("replacement");
        await Assert.That(reopened.Manifest.Projects.Single().ProjectStateId).IsEqualTo(previous.ProjectStateId);
        var confirmed = await fixture.Store.OpenAsync(replacement, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(confirmed.Manifest.Projects.Single().Identity).IsEqualTo(identity);
        var retired = await fixture.Store.OpenAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(retired.Manifest.Projects.Count).IsEqualTo(0);
    }

    /// <summary>A portable repository configuration cannot authorize a write to another checkout.</summary>
    [Test]
    public async Task UntrustedRelinkMarkerDoesNotRetireAnotherCheckoutAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        var original = fixture.Service.State.Projects.Single().Registration;
        var replacement = Path.Combine(fixture.Root, "untrusted");
        Directory.CreateDirectory(replacement);
        await fixture.InspectAsync(fixture.Root, replacement, CancellationToken.None).ConfigureAwait(false);
        await RepositoryLocalProjectStore.WriteAsync(replacement, original with { CheckoutPath = "untrusted", }, CancellationToken.None)
            .ConfigureAwait(false);
        var copied = (await RepositoryLocalProjectStore.ReadConfigurationAsync(replacement, CancellationToken.None)
            .ConfigureAwait(false))!;
        await RepositoryLocalProjectStore.WriteAsync(Path.Combine(replacement, ".devagents", "project.json"),
            copied with { Removed = true, RelinkSource = fixture.Checkout, }, CancellationToken.None).ConfigureAwait(false);

        var reopened = await fixture.Store.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(reopened.Manifest.Projects.Single().Identity).IsEqualTo(identity);
        await Assert.That(reopened.Manifest.Projects.Single().CheckoutPath).IsEqualTo("repo");
        var source = await RepositoryLocalProjectStore.ReadConfigurationAsync(fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(source!.Removed).IsNull();
    }

    /// <summary>Rejecting a relink while managed work remains leaves the source openable.</summary>
    [Test]
    public async Task RelinkWithActiveWorktreeLeavesSourceUsableAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        var project = fixture.Service.State.Projects.Single().Registration;
        Directory.CreateDirectory(Path.Combine(fixture.Checkout, ".devagents", "worktrees", "active"));
        var replacement = Path.Combine(fixture.Root, "replacement");
        Directory.CreateDirectory(replacement);
        await Assert.That(() => fixture.Service.RegisterAsync(replacement, "origin", project.ConnectionId, true, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That((await fixture.Relinks.ReadAsync(CancellationToken.None).ConfigureAwait(false)).Count).IsEqualTo(0);
        var reopened = await fixture.Store.OpenAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(reopened.Manifest.Projects.Single().Identity).IsEqualTo(identity);
    }
}