// -----------------------------------------------------------------------
// <copyright file="ProjectGuidanceTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Text;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Workspaces;
using DevAgents.Infrastructure.Chat;
using DevAgents.Infrastructure.Issues;
using DevAgents.Infrastructure.Tasks;
using DevAgents.Infrastructure.Workspaces;

using Microsoft.Extensions.Logging.Abstractions;

namespace DevAgents.Tests;

internal sealed class ProjectGuidanceTests
{
    [Test]
    public async Task PlanningCheckoutUsesRequestedCommitAndPreservesOwnerCheckoutAsync()
    {
        using var fixture = new WorkspaceFixture();
        await GitAsync(fixture.Checkout, "init").ConfigureAwait(false);
        var source = Path.Combine(fixture.Checkout, "sample.txt");
        await File.WriteAllTextAsync(source, "Target branch content").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "add", ".").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "-c", "user.name=Test", "-c", "user.email=test@example.test", "-c", "commit.gpgsign=false",
            "commit", "-m", "Target").ConfigureAwait(false);
        var revision = (await GitAsync(fixture.Checkout, "rev-parse", "HEAD").ConfigureAwait(false)).Trim();
        await File.WriteAllTextAsync(source, "Owner's uncommitted content").ConfigureAwait(false);
        var inspector = new GitCheckoutInspector();
        var checkout = await inspector.OpenPlanningCheckoutAsync(fixture.Checkout, revision, CancellationToken.None).ConfigureAwait(false);
        await using (checkout.ConfigureAwait(false))
        {
            await Assert.That((await GitAsync(checkout.Directory, "rev-parse", "HEAD").ConfigureAwait(false)).Trim()).IsEqualTo(revision);
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(checkout.Directory, "sample.txt")).ConfigureAwait(false))
                .IsEqualTo("Target branch content");
        }

        await Assert.That(Directory.Exists(checkout.Directory)).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(source).ConfigureAwait(false)).IsEqualTo("Owner's uncommitted content");
    }

    [Test]
    public async Task InspectCommittedTreeInsteadOfWorkingFilesAsync()
    {
        using var fixture = new WorkspaceFixture();
        await GitAsync(fixture.Checkout, "init").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "remote", "add", "origin", "https://github.com/owner/repo.git").ConfigureAwait(false);
        var guidancePath = Path.Combine(fixture.Checkout, "docs", "product", "README.md");
        Directory.CreateDirectory(Path.GetDirectoryName(guidancePath)!);
        await File.WriteAllTextAsync(guidancePath, "Committed product guidance").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "add", ".").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "-c", "user.name=Test", "-c", "user.email=test@example.test", "-c", "commit.gpgsign=false",
            "commit", "-m", "Test guidance").ConfigureAwait(false);
        var revision = (await GitAsync(fixture.Checkout, "rev-parse", "HEAD").ConfigureAwait(false)).Trim();
        File.Delete(guidancePath);
        var uncommitted = Path.Combine(fixture.Checkout, "build", "verify.ps1");
        Directory.CreateDirectory(Path.GetDirectoryName(uncommitted)!);
        await File.WriteAllTextAsync(uncommitted, "throw 'must not execute'").ConfigureAwait(false);

        var inspector = new GitCheckoutInspector();
        var checkout = await inspector.InspectAsync(fixture.Root, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(checkout.Remotes[0].FullName).IsEqualTo("owner/repo");
        var result = await inspector.InspectGuidanceAsync(fixture.Checkout, "main", revision, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.RevisionAvailable).IsTrue();
        await Assert.That(result.Files.Single(item => item.Path == "docs/product/README.md").Present).IsTrue();
        await Assert.That(result.Files.Single(item => item.Path == "build/verify.ps1").Present).IsFalse();
        var missing = await inspector.InspectGuidanceAsync(fixture.Checkout, "main", new string('f', 40), CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(missing.RevisionAvailable).IsFalse();
        await Assert.That(File.Exists(uncommitted)).IsTrue();
        await Assert.That(File.Exists(guidancePath)).IsFalse();
    }

    [Test]
    public async Task ExplicitInspectionUsesEffectiveGitRemoteAsync()
    {
        using var fixture = new WorkspaceFixture();
        await GitAsync(fixture.Checkout, "init").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "remote", "add", "origin", "https://github.com/owner/repo.git").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "config", "--local", "url.https://github.com/other/.insteadOf", "https://github.com/owner/")
            .ConfigureAwait(false);
        var inspector = new GitCheckoutInspector();
        var checkout = await inspector.InspectAsync(fixture.Root, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(checkout.Remotes.Single().FullName).IsEqualTo("other/repo");
    }

    [Test]
    public async Task DiscoveryFindsNestedGitRootsWithoutWritingWorkspaceFilesAsync()
    {
        using var fixture = new WorkspaceFixture();
        var nested = Path.Combine(fixture.Root, "group", "other");
        Directory.CreateDirectory(nested);
        await GitAsync(fixture.Checkout, "init").ConfigureAwait(false);
        await GitAsync(nested, "init").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "remote", "add", "origin", "https://github.com/owner/repo.git").ConfigureAwait(false);

        var malformed = Path.Combine(fixture.Root, "malformed");
        Directory.CreateDirectory(malformed);
        await File.WriteAllTextAsync(Path.Combine(malformed, ".git"), "invalid marker").ConfigureAwait(false);
        var inspector = new GitCheckoutInspector();
        var checkouts = await inspector.DiscoverAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(checkouts.Count).IsEqualTo(2);
        await Assert.That(checkouts.Single(item => item.RelativePath == "repo").Remotes.Count).IsEqualTo(1);
        await Assert.That(checkouts.Single(item => item.RelativePath == "group/other").Remotes.Count).IsEqualTo(0);

        var single = await inspector.DiscoverAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(single.Count).IsEqualTo(1);
        await Assert.That(single[0].RelativePath).IsEqualTo(".");
        var document = await fixture.Store.OpenAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(File.Exists(Path.Combine(fixture.Checkout, ".git", "devagents.workspace.json"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(fixture.Checkout, "devagents.workspace.json"))).IsFalse();
        var reopened = await fixture.Store.ReadAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(reopened!.Manifest.WorkspaceId)
            .IsEqualTo(document.Manifest.WorkspaceId);
        await Assert.That((await GitAsync(fixture.Checkout, "status", "--short").ConfigureAwait(false)).Trim()).IsEqualTo("");
    }

    [Test]
    public async Task SingleRepositoryDoesNotWriteIntoAnotherCheckoutsMetadataAsync()
    {
        using var fixture = new WorkspaceFixture();
        await GitAsync(fixture.Checkout, "init").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "-c", "user.name=Test", "-c", "user.email=test@example.test", "-c", "commit.gpgsign=false",
            "commit", "--allow-empty", "-m", "Initial").ConfigureAwait(false);
        var linked = Path.Combine(fixture.Root, "linked");
        await GitAsync(fixture.Checkout, "worktree", "add", "--detach", linked).ConfigureAwait(false);
        var document = await fixture.Store.OpenAsync(linked, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(document.Manifest.Projects.Count).IsEqualTo(0);
        await Assert.That(Directory.EnumerateFiles(Path.Combine(fixture.Checkout, ".git"), "devagents.workspace.json",
            SearchOption.AllDirectories).Any()).IsFalse();
    }

    [Test]
    public async Task DiscoveryAndStorageExcludeNonIndependentCheckoutsAsync()
    {
        using var fixture = new WorkspaceFixture();
        await GitAsync(fixture.Checkout, "init").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "remote", "add", "origin", "https://github.com/owner/repo.git").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "-c", "user.name=Test", "-c", "user.email=test@example.test", "-c", "commit.gpgsign=false",
            "commit", "--allow-empty", "-m", "Initial").ConfigureAwait(false);
        var linked = Path.Combine(fixture.Root, "repo-worktree");
        await GitAsync(fixture.Checkout, "worktree", "add", "--detach", linked).ConfigureAwait(false);

        var inspector = new GitCheckoutInspector();
        var checkouts = await inspector.DiscoverAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(checkouts.Count).IsEqualTo(1);
        await Assert.That(checkouts[0].RelativePath).IsEqualTo("repo");

        var nested = Path.Combine(fixture.Checkout, "plain-directory");
        Directory.CreateDirectory(nested);
        var taskStore = new FileTaskRepository(Path.Combine(fixture.Root, "legacy"));
        var identity = new RepositoryIdentity(RepositoryPlatform.GitHub, new("https://api.github.com/"), 42);
        foreach (var directory in new[] { nested, linked, })
        {
            await Assert.That(() => taskStore.BeginUnitOfWorkAsync(Guid.NewGuid(), identity, directory, CancellationToken.None))
                .Throws<InvalidOperationException>();
            await Assert.That(Directory.Exists(Path.Combine(directory, ".devagents"))).IsFalse();
        }
    }

    /// <summary>
    /// Project-managed content is excluded even when it contains independent Git checkouts.
    /// </summary>
    [Test]
    public async Task DiscoveryDoesNotEnterDevAgentsStorageAsync()
    {
        using var fixture = new WorkspaceFixture();
        await GitAsync(fixture.Checkout, "init").ConfigureAwait(false);
        var managedCheckout = Path.Combine(fixture.Root, ".devagents", "worktrees", "nested");
        Directory.CreateDirectory(managedCheckout);
        await GitAsync(managedCheckout, "init").ConfigureAwait(false);

        var inspector = new GitCheckoutInspector();
        var checkouts = await inspector.DiscoverAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(checkouts.Count).IsEqualTo(1);
        await Assert.That(checkouts[0].RelativePath).IsEqualTo("repo");
    }

    /// <summary>
    /// Opening a managed worktree resolves the original repository and its existing registration.
    /// </summary>
    [Test]
    public async Task OpeningLinkedWorktreeOpensOwningRepositoryAsync()
    {
        using var fixture = new WorkspaceFixture();
        await GitAsync(fixture.Checkout, "init").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "remote", "add", "origin", "https://github.com/owner/repo.git").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "-c", "user.name=Test", "-c", "user.email=test@example.test", "-c", "commit.gpgsign=false",
            "commit", "--allow-empty", "-m", "Initial").ConfigureAwait(false);
        var linked = Path.Combine(fixture.Checkout, ".devagents", "worktrees", "task");
        Directory.CreateDirectory(Path.GetDirectoryName(linked)!);
        await GitAsync(fixture.Checkout, "worktree", "add", "--detach", linked).ConfigureAwait(false);
        var manifests = fixture.Store;
        using var service = new WorkspaceService(manifests, fixture, [fixture, fixture.GitLabProvider,],
            new GitCheckoutInspector(), fixture,
            NullLogger<WorkspaceService>.Instance, fixture.CatalogStore);

        await service.OpenAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await service.ConnectAsync("fixture-token", true, null, CancellationToken.None).ConfigureAwait(false);
        var identity = await service.RegisterAsync(fixture.Checkout, "origin", service.State.Connections.Single().Connection.Id, false,
            CancellationToken.None).ConfigureAwait(false);
        var stateId = service.State.Projects.Single().Registration.ProjectStateId;
        var viewId = service.State.Manifest!.WorkspaceId;
        await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        var ignored = await GitAsync(fixture.Checkout, "check-ignore", ".devagents/project.json", ".devagents/worktrees/task")
            .ConfigureAwait(false);
        await Assert.That(ignored).Contains(".devagents/project.json");
        await Assert.That(ignored).Contains(".devagents/worktrees/task");
        await Assert.That((await GitAsync(fixture.Checkout, "status", "--short").ConfigureAwait(false)).Trim()).IsEqualTo("");

        var discovered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.StateChanged += (_, _) =>
        {
            if (service.State.DiscoveredCheckouts.Count == 0)
            {
                return;
            }

            discovered.TrySetResult();
        };
        await service.OpenAsync(linked, CancellationToken.None).ConfigureAwait(false);
        await discovered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await Assert.That(service.State.Root).IsEqualTo(WorkspacePaths.Resolve(fixture.Checkout, "."));
        await Assert.That(service.State.Manifest!.WorkspaceId).IsEqualTo(viewId);
        await Assert.That(service.State.Projects.Single().Registration.Identity).IsEqualTo(identity);
        await Assert.That(service.State.Projects.Single().Registration.ProjectStateId).IsEqualTo(stateId);
        await Assert.That(service.State.DiscoveredCheckouts.Single().RelativePath).IsEqualTo(".");
    }

    /// <summary>Registration preserves existing tracked repository files and refuses to write local coordination data among them.</summary>
    [Test]
    public async Task RegistrationRejectsTrackedDevAgentsStorageAsync()
    {
        using var fixture = new WorkspaceFixture();
        await GitAsync(fixture.Checkout, "init").ConfigureAwait(false);
        var storage = Path.Combine(fixture.Checkout, ".devagents");
        Directory.CreateDirectory(storage);
        var existing = Path.Combine(storage, "owned.txt");
        await File.WriteAllTextAsync(existing, "Repository-owned content").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "add", "-f", ".devagents/owned.txt").ConfigureAwait(false);

        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.ConnectAsync("fixture-token", true, null, CancellationToken.None).ConfigureAwait(false);
        var connectionId = fixture.Service.State.Connections.Single().Connection.Id;
        await Assert.That(() => fixture.Service.RegisterAsync(fixture.Checkout, "origin", connectionId, false, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(await File.ReadAllTextAsync(existing).ConfigureAwait(false)).IsEqualTo("Repository-owned content");
        await Assert.That(File.Exists(Path.Combine(storage, ".gitignore"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(storage, "project.json"))).IsFalse();
    }

    /// <summary>Managed data cannot be registered when the existing ignore pattern does not ignore every file.</summary>
    [Test]
    [Arguments("!project.json\n", false)]
    [Arguments(" *\n", false)]
    [Arguments("*", true)]
    public async Task RegistrationRejectsIncompleteGitIgnoreAsync(string pattern, bool utf16)
    {
        using var fixture = new WorkspaceFixture();
        await GitAsync(fixture.Checkout, "init").ConfigureAwait(false);
        var storage = Path.Combine(fixture.Checkout, ".devagents");
        Directory.CreateDirectory(storage);
        var ignore = Path.Combine(storage, ".gitignore");
        var encoding = utf16 ? Encoding.Unicode : new UTF8Encoding(false);
        await File.WriteAllTextAsync(ignore, pattern, encoding).ConfigureAwait(false);
        var original = await File.ReadAllBytesAsync(ignore).ConfigureAwait(false);
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.ConnectAsync("fixture-token", true, null, CancellationToken.None).ConfigureAwait(false);
        var connection = fixture.Service.State.Connections.Single().Connection.Id;
        await Assert.That(() => fixture.Service.RegisterAsync(fixture.Checkout, "origin", connection, false, CancellationToken.None))
            .Throws<InvalidDataException>();
        var retained = await File.ReadAllBytesAsync(ignore).ConfigureAwait(false);
        await Assert.That(retained.SequenceEqual(original)).IsTrue();
        await Assert.That(File.Exists(Path.Combine(storage, "project.json"))).IsFalse();
    }

    [Test]
    public async Task UntrackedStorageStillRejectsReadsForAnotherProjectAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        var otherStateId = Guid.NewGuid();
        var tasks = new FileTaskRepository(Path.Combine(fixture.Root, "legacy"));
        var issues = new FileManagedIssueRepository();
        var chat = new ChatProjectStore(Path.Combine(fixture.Root, "legacy-chat"));

        await Assert.That(() => tasks.ReadAsync(otherStateId, identity, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(() => issues.ReadAsync(otherStateId, identity, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(() => chat.ReadProjectAsync(otherStateId, identity, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidOperationException>();
    }

    /// <summary>Tracked metadata blocks project reads, writes and reopen.</summary>
    [Test]
    public async Task ExistingTrackedStorageRejectsReopenAndTaskMutationAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        var registration = fixture.Service.State.Projects.Single().Registration;
        var path = Path.Combine(fixture.Checkout, ".devagents", "project.json");
        var original = await File.ReadAllTextAsync(path).ConfigureAwait(false);
        var tasks = new FileTaskRepository(Path.Combine(fixture.Root, "legacy"));
        var claim = await tasks.BeginUnitOfWorkAsync(registration.ProjectStateId, identity, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            await GitAsync(fixture.Checkout, "add", "-f", ".devagents/project.json").ConfigureAwait(false);
            await Assert.That(() => claim.CommitAsync(claim.Data, CancellationToken.None)).Throws<InvalidOperationException>();
        }

        await Assert.That(() => fixture.Store.OpenAsync(fixture.Root, CancellationToken.None)).Throws<InvalidOperationException>();
        var issues = new FileManagedIssueRepository();
        var chat = new ChatProjectStore(Path.Combine(fixture.Root, "legacy-chat"));
        var stateId = registration.ProjectStateId;
        await Assert.That(() => tasks.FindTaskAsync(stateId, identity, fixture.Checkout, 1, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(() => tasks.ReadPreviewAsync(stateId, identity, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(() => issues.FindIssueAsync(stateId, identity, fixture.Checkout, 1, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(() => chat.ReadProjectAsync(stateId, identity, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(() => tasks.BeginUnitOfWorkAsync(stateId, identity, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(await File.ReadAllTextAsync(path).ConfigureAwait(false)).IsEqualTo(original);
    }

    /// <summary>Legacy registration in a verified independent repository's separate Git metadata directory is migrated.</summary>
    [Test]
    public async Task SeparateGitDirectoryLegacyRegistrationMigratesAsync()
    {
        using var fixture = new WorkspaceFixture();
        var metadata = Path.Combine(fixture.Checkout, "metadata");
        await GitAsync(fixture.Checkout, "init", "--separate-git-dir", metadata).ConfigureAwait(false);
        var connection = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, new("https://api.github.com/"), 7, "owner");
        var identity = new RepositoryIdentity(RepositoryPlatform.GitHub, connection.ApiBaseUri, 42);
        var project = new ProjectRegistration(identity, connection.Id, 3, "owner/repo", "main", ".", "origin", null,
            IssueIntakeRule.Default, 60);
        var legacy = new WorkspaceManifest(1, Guid.NewGuid(), [project,], [connection,]);
        var path = Path.Combine(metadata, "devagents.workspace.json");
        var original = JsonSerializer.Serialize(legacy, RepositoryLocalProjectStore.Json);
        await File.WriteAllTextAsync(path, original).ConfigureAwait(false);
        var migrated = await fixture.Store.OpenAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(migrated.Manifest.Projects.Single().Identity).IsEqualTo(identity);
        await Assert.That(migrated.Manifest.Projects.Single().ProjectStateId).IsEqualTo(legacy.WorkspaceId);
        await Assert.That(await File.ReadAllTextAsync(path).ConfigureAwait(false)).IsEqualTo(original);
    }

    [Test]
    public async Task BatchedGuidanceInspectionReportsPresentAndMissingFilesAsync()
    {
        using var fixture = new WorkspaceFixture();
        await GitAsync(fixture.Checkout, "init").ConfigureAwait(false);
        var product = Path.Combine(fixture.Checkout, "docs", "product", "README.md");
        var principles = Path.Combine(fixture.Checkout, "docs", "principles", "README.md");
        Directory.CreateDirectory(Path.GetDirectoryName(product)!);
        Directory.CreateDirectory(Path.GetDirectoryName(principles)!);
        await File.WriteAllTextAsync(product, "Product").ConfigureAwait(false);
        await File.WriteAllTextAsync(principles, "Principles").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "add", ".").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "-c", "user.name=Test", "-c", "user.email=test@example.test", "-c", "commit.gpgsign=false",
            "commit", "-m", "Guidance").ConfigureAwait(false);
        var revision = (await GitAsync(fixture.Checkout, "rev-parse", "HEAD").ConfigureAwait(false)).Trim();

        var inspector = new GitCheckoutInspector();
        var result = await inspector.InspectGuidanceAsync(fixture.Checkout, "main", revision, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(result.RevisionAvailable).IsTrue();
        await Assert.That(result.Files.Count).IsEqualTo(6);
        await Assert.That(result.Files.Single(file => file.Path == "docs/product/README.md").Present).IsTrue();
        await Assert.That(result.Files.Single(file => file.Path == "docs/principles/README.md").Present).IsTrue();
        await Assert.That(result.Files.Single(file => file.Path == "build/verify.ps1").Present).IsFalse();
    }

    [Test]
    [Arguments(RepositoryPlatform.GitHub, "https://github.com/owner/repo.git")]
    [Arguments(RepositoryPlatform.GitLab, "ssh://git@gitlab.example.test:2222/group/sub/repo.git")]
    public async Task ExplicitConnectConfiguresOriginWithoutOverwritingExistingRemoteAsync(
        RepositoryPlatform provider, string address)
    {
        using var fixture = new WorkspaceFixture();
        await GitAsync(fixture.Checkout, "init").ConfigureAwait(false);
        var inspector = new GitCheckoutInspector();
        var connected = await inspector.ConfigureRemoteAsync(fixture.Root, fixture.Checkout, provider, address, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(connected.Remotes.Count).IsEqualTo(1);
        await Assert.That(connected.Remotes[0].Address).IsEqualTo(address);
        await Assert.That((await GitAsync(fixture.Checkout, "remote", "get-url", "origin").ConfigureAwait(false)).Trim())
            .IsEqualTo(address);
        var other = provider == RepositoryPlatform.GitHub
            ? "https://github.com/another/repo.git" : "https://gitlab.example.test/another/repo.git";
        await Assert.That(() => inspector.ConfigureRemoteAsync(fixture.Root, fixture.Checkout, provider, other, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That((await GitAsync(fixture.Checkout, "remote", "get-url", "origin").ConfigureAwait(false)).Trim())
            .IsEqualTo(address);
    }

    [Test]
    public async Task RejectsCredentialBearingRemoteWithoutChangingGitConfigurationAsync()
    {
        using var fixture = new WorkspaceFixture();
        await GitAsync(fixture.Checkout, "init").ConfigureAwait(false);
        var inspector = new GitCheckoutInspector();
        await Assert.That(() => inspector.ConfigureRemoteAsync(fixture.Root, fixture.Checkout,
            RepositoryPlatform.GitHub, "https://secret@github.com/owner/repo.git",
            CancellationToken.None)).Throws<ArgumentException>();
        await Assert.That((await GitAsync(fixture.Checkout, "remote").ConfigureAwait(false)).Trim()).IsEqualTo("");
    }

    /// <summary>
    /// Task preparation reads required committed guidance without changing a dirty checkout.
    /// </summary>
    [Test]
    public async Task ReadPreparationGuidanceUsesExactCommitAsync()
    {
        using var fixture = new WorkspaceFixture();
        await GitAsync(fixture.Checkout, "init").ConfigureAwait(false);
        string[] required =
        [
            "docs/product/README.md", "docs/principles/README.md", "docs/architecture/README.md",
            "docs/development/commits.md", "docs/development/verification.md", "build/verify.ps1",
        ];
        foreach (var file in required)
        {
            var path = Path.Combine(fixture.Checkout, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, "Committed " + file).ConfigureAwait(false);
        }

        await GitAsync(fixture.Checkout, "add", ".").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "-c", "user.name=Test", "-c", "user.email=test@example.test", "-c", "commit.gpgsign=false",
            "commit", "-m", "Committed preparation context").ConfigureAwait(false);
        var revision = (await GitAsync(fixture.Checkout, "rev-parse", "HEAD").ConfigureAwait(false)).Trim();
        var modified = Path.Combine(fixture.Checkout, required[0]);
        await File.WriteAllTextAsync(modified, "Uncommitted edit").ConfigureAwait(false);
        var before = await GitAsync(fixture.Checkout, "status", "--porcelain").ConfigureAwait(false);
        var inspector = new GitCheckoutInspector();
        var context = await inspector.ReadGuidanceAsync(fixture.Checkout, "main", revision, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(context.Count).IsEqualTo(required.Length);
        await Assert.That(context[required[0]]).IsEqualTo("Committed " + required[0]);
        await Assert.That(await GitAsync(fixture.Checkout, "status", "--porcelain").ConfigureAwait(false)).IsEqualTo(before);
        await Assert.That(await File.ReadAllTextAsync(modified).ConfigureAwait(false)).IsEqualTo("Uncommitted edit");
    }

    private static async Task<string> GitAsync(string checkout, params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = checkout,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Git unavailable.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(await error.ConfigureAwait(false));
        }

        return await output.ConfigureAwait(false);
    }
}