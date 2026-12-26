// -----------------------------------------------------------------------
// <copyright file="WorkspaceOpeningTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Workspaces;

using Microsoft.Extensions.Logging.Abstractions;

namespace DevAgents.Tests;

internal sealed class WorkspaceOpeningTests
{
    [Test]
    public async Task CatalogSynchronizesClosedWorkspaceWithoutChangingActiveScopeAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var root = fixture.Service.State.Root!;
        await fixture.Service.UpdateScopeSettingsAsync(new(root), new(30), CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        fixture.DiscoverCheckout = true;
        var preview = await fixture.Service.SynchronizeCatalogAsync(root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.Service.State.Root).IsNull();
        await Assert.That(preview.Projects.Single().Project.Issues.State).IsEqualTo(IssueSyncState.Fresh);
        await Assert.That(preview.Projects.Single().Project.Issues.Issues.Count).IsEqualTo(1);
        var synchronizedAt = preview.Projects.Single().Project.Issues.FinishedAt!.Value;
        await Assert.That(preview.NextSynchronizationAt >= synchronizedAt.AddSeconds(30)).IsTrue();
        await Assert.That(preview.NextSynchronizationAt < synchronizedAt.AddSeconds(90)).IsTrue();
    }

    [Test]
    public async Task ClosedCatalogRetainsFreshEligibleIssuesUntilInheritedRefreshIsDueAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var root = fixture.Service.State.Root!;
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        using var cache = new DevAgents.Infrastructure.Workspaces.WorkspaceCacheStore(Path.Combine(fixture.Root, "cache"));
        using var service = new WorkspaceService(fixture.Store, fixture, [fixture,], fixture, fixture,
            NullLogger<WorkspaceService>.Instance, fixture.CatalogStore, cache);
        await service.OpenAsync(root, CancellationToken.None).ConfigureAwait(false);
        await service.RefreshDueAsync(CancellationToken.None).ConfigureAwait(false);
        await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        var reads = fixture.Reads;
        var directory = await service.ReadCatalogDirectoryAsync(root, CancellationToken.None).ConfigureAwait(false);
        fixture.DiscoveryStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.DiscoveryGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var cached = new TaskCompletionSource<ProjectObservation>(TaskCreationOptions.RunContinuationsAsynchronously);
        var progress = new Progress<ProjectObservation>(project =>
        {
            if (!project.IsStartupPreview || project.Issues.Issues.Count == 0)
            {
                return;
            }

            cached.TrySetResult(project);
        });
        var synchronization = service.SynchronizeCatalogAsync(root, CancellationToken.None, progress, directory);
        try
        {
            await fixture.DiscoveryStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            var cachedProject = await cached.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await Assert.That(cachedProject.Issues.Issues.Count).IsEqualTo(1);
            await Assert.That(synchronization.IsCompleted).IsFalse();
        }
        finally
        {
            fixture.DiscoveryGate.TrySetResult();
        }

        var preview = await synchronization.ConfigureAwait(false);
        await Assert.That(fixture.Reads).IsEqualTo(reads);
        await Assert.That(preview.Projects.Single().Project.Issues.State).IsEqualTo(IssueSyncState.Fresh);
        await Assert.That(preview.Projects.Single().Project.Issues.Issues.Single().IsCandidate).IsTrue();
    }

    [Test]
    public async Task WorkspaceNameAndInheritedSettingsSurviveReopeningAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var root = fixture.Service.State.Root!;
        var project = fixture.Service.State.Projects.Single().Registration;
        var application = new WorkspaceSettingsScope(null);
        var workspace = new WorkspaceSettingsScope(root);
        var group = new WorkspaceSettingsScope(root, RepositoryPlatform.GitHub, "github.com", "owner");
        var projectScope = group with { ProjectStateId = project.ProjectStateId, };
        var rootSettings = await fixture.Service.ReadScopeSettingsAsync(group, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(rootSettings.Overrides.ConnectionId).IsNull();
        await Assert.That(rootSettings.Effective.ConnectionId).IsEqualTo(project.ConnectionId);
        var childSettings = await fixture.Service.ReadScopeSettingsAsync(group with { NamespacePath = "owner/sub", },
                CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(childSettings.Overrides.ConnectionId).IsNull();
        await Assert.That(childSettings.Parent.ConnectionId).IsEqualTo(project.ConnectionId);
        await Assert.That(childSettings.Effective.ConnectionId).IsEqualTo(project.ConnectionId);
        await fixture.Service.RenameRecentWorkspaceAsync(root, "My workspace", CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.UpdateScopeSettingsAsync(application, new(600), CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.UpdateScopeSettingsAsync(workspace, new(120), CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.UpdateScopeSettingsAsync(group, new(45), CancellationToken.None).ConfigureAwait(false);
        await Assert.That((await fixture.Service.ReadScopeSettingsAsync(projectScope, CancellationToken.None).ConfigureAwait(false))
            .Effective.IssueSyncIntervalSeconds).IsEqualTo(45);

        await fixture.Service.UpdateScopeSettingsAsync(projectScope, new(30), CancellationToken.None).ConfigureAwait(false);
        await Assert.That((await fixture.Service.ReadScopeSettingsAsync(projectScope, CancellationToken.None).ConfigureAwait(false))
            .Effective.IssueSyncIntervalSeconds).IsEqualTo(30);
        await fixture.Service.UpdateScopeSettingsAsync(projectScope, new(), CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.OpenAsync(root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That((await fixture.Service.ReadRecentWorkspacesAsync(CancellationToken.None).ConfigureAwait(false)).Single().Name)
            .IsEqualTo("My workspace");
        await Assert.That((await fixture.Service.ReadScopeSettingsAsync(projectScope, CancellationToken.None).ConfigureAwait(false))
            .Effective.IssueSyncIntervalSeconds).IsEqualTo(45);
        await fixture.Service.ForgetRecentWorkspaceAsync(root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(Directory.Exists(root)).IsTrue();
    }

    [Test]
    public async Task OpeningDiscoversCheckoutBeforeAnyRemoteConnectionAsync()
    {
        using var fixture = new WorkspaceFixture() { DiscoverCheckout = true, };
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.Service.State.DiscoveredCheckouts.Count).IsEqualTo(1);
        await Assert.That(fixture.Service.State.Projects.Count).IsEqualTo(0);
        await Assert.That(() => fixture.Service.ResolveExecutionDirectory("repo")).Throws<InvalidOperationException>();
        await Assert.That(fixture.Reads).IsEqualTo(0);
        await Assert.That((await fixture.Service.ReadRecentWorkspacesAsync(CancellationToken.None).ConfigureAwait(false))[0].Path)
            .IsEqualTo(DevAgents.Application.Workspaces.WorkspacePaths.Resolve(fixture.Root, "."));
        await fixture.Service.ForgetRecentWorkspaceAsync(fixture.Service.State.Root!, CancellationToken.None).ConfigureAwait(false);
        var remaining = await fixture.Service.ReadRecentWorkspacesAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(remaining.Count).IsEqualTo(0);
    }

    [Test]
    public async Task ConnectingAutomaticallyRegistersDiscoveredGitHubCheckoutAsync()
    {
        using var fixture = new WorkspaceFixture() { DiscoverCheckout = true, };
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.ConnectAsync("fixture-token", true, null, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.Service.State.Projects.Count).IsEqualTo(1);
        await Assert.That(fixture.Service.State.Projects[0].Issues.State).IsEqualTo(IssueSyncState.Fresh);
        await Assert.That(fixture.ChoiceReads).IsEqualTo(0);
        await Assert.That(fixture.Service.State.Projects[0].Issues.Choices.Labels.Single().Name).IsEqualTo("bug");
        await Assert.That(fixture.Service.State.Projects[0].Issues.Choices.Assignees.Single().Login).IsEqualTo("owner");
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.Service.State.Projects.Count).IsEqualTo(1);
        await Assert.That(fixture.Service.State.Projects[0].Registration.Identity.RepositoryId).IsEqualTo(42);
    }

    [Test]
    public async Task AutomaticBindingReinspectsRemoteAfterDiscoveryAsync()
    {
        using var fixture = new WorkspaceFixture() { DiscoverCheckout = true, };
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        fixture.RemoteFullName = "owner/renamed";
        fixture.Repository = fixture.Repository with { FullName = fixture.RemoteFullName, };
        await fixture.Service.ConnectAsync("fixture-token", true, null, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.FirstRequestedRepository).IsEqualTo("owner/renamed");
        await Assert.That(fixture.Service.State.Projects[0].Registration.LastKnownFullName).IsEqualTo("owner/renamed");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ExplicitConnectionUsesSelectedRemoteAsync(bool reconnect)
    {
        using var fixture = new WorkspaceFixture()
        {
            DiscoverCheckout = true,
            AlternateRemote = new("upstream", "other/repo"),
        };
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        Guid? connection = null;
        if (reconnect)
        {
            fixture.RepositoryLookupFailure = new("Repository access denied.", false, false);
            await fixture.Service.ConnectAsync("original-token", true, null, CancellationToken.None).ConfigureAwait(false);
            connection = fixture.Service.State.Connections[0].Connection.Id;
            fixture.RepositoryLookupFailure = null;
        }

        fixture.Repository = fixture.Repository with { FullName = "other/repo", };
        var selection = new WorkspaceRemoteSelection(fixture.Service.State.Root!, "repo", "upstream", "other/repo");
        await fixture.Service.ConnectAsync("fixture-token", true, connection, CancellationToken.None, selection).ConfigureAwait(false);
        await Assert.That(fixture.Service.State.Projects.Single().Registration.RemoteName).IsEqualTo("upstream");
        await Assert.That(fixture.Service.State.Projects.Single().Registration.LastKnownFullName).IsEqualTo("other/repo");
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task ExplicitConnectionReportsDeniedRepositoryWithoutSavingCredentialAsync()
    {
        using var fixture = new WorkspaceFixture()
        {
            DiscoverCheckout = true,
            RepositoryLookupFailure = new("Repository access denied.", false, false),
        };
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        var selection = new WorkspaceRemoteSelection(fixture.Service.State.Root!, "repo", "origin", fixture.RemoteFullName);
        await Assert.That(() => fixture.Service.ConnectAsync("fixture-token", true, null, CancellationToken.None, selection))
            .Throws<DevAgents.Application.Projects.ProviderReadException>();
        await Assert.That(fixture.Service.State.Connections.Count).IsEqualTo(0);
        await Assert.That(fixture.Service.State.Projects.Count).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ExplicitConnectionFinishesBeforeIssueSynchronizationAsync(bool useExistingConnection)
    {
        using var fixture = new WorkspaceFixture() { DiscoverCheckout = !useExistingConnection, };
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.IssueGate = gate;
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        var selection = new WorkspaceRemoteSelection(fixture.Service.State.Root!, "repo", "origin", fixture.RemoteFullName);
        Task connect;
        if (useExistingConnection)
        {
            await fixture.Service.ConnectAsync("fixture-token", true, null, CancellationToken.None).ConfigureAwait(false);
            var connection = fixture.Service.State.Connections.Single().Connection.Id;
            connect = fixture.Service.RegisterAsync(fixture.Checkout, "origin", connection, false, CancellationToken.None, selection);
        }
        else
        {
            connect = fixture.Service.ConnectAsync("fixture-token", true, null, CancellationToken.None, selection);
        }

        try
        {
            await fixture.IssueStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await connect.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await Assert.That(fixture.Service.State.Projects.Count).IsEqualTo(1);
        }
        finally
        {
            gate.TrySetResult();
            await connect.ConfigureAwait(false);
            var identity = fixture.Service.State.Projects.Single().Registration.Identity;
            await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        }
    }

    [Test]
    public async Task DeniedSelectedRepositoryDoesNotReplaceExistingCredentialAsync()
    {
        using var fixture = new WorkspaceFixture()
        {
            DiscoverCheckout = true,
            RepositoryLookupFailure = new("Repository access denied.", false, false),
        };
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.ConnectAsync("existing-token", true, null, CancellationToken.None).ConfigureAwait(false);
        var connection = fixture.Service.State.Connections.Single().Connection.Id;
        var selection = new WorkspaceRemoteSelection(fixture.Service.State.Root!, "repo", "origin", fixture.RemoteFullName);
        await Assert.That(() => fixture.Service.ConnectAsync("wrong-token", true, connection, CancellationToken.None, selection))
            .Throws<DevAgents.Application.Projects.ProviderReadException>();
        var catalog = await fixture.CatalogStore.ReadAsync(CancellationToken.None).ConfigureAwait(false);
        var credential = await fixture.ReadAsync(catalog.Connections.Single(item => item.Id == connection).CredentialId,
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(credential!.Token).IsEqualTo("existing-token");
        await Assert.That(fixture.Service.State.Projects.Count).IsEqualTo(0);
    }

    [Test]
    public async Task RemoteConfigurationRejectsStaleWorkspaceContextAsync()
    {
        using var fixture = new WorkspaceFixture() { DiscoverCheckout = true, };
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => fixture.Service.ConfigureRemoteAsync(Path.Combine(fixture.Root, "old-workspace"), "repo",
            RepositoryPlatform.GitHub, "https://github.com/other/repo.git", CancellationToken.None)).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task ExplicitRegistrationRejectsChangedRemoteAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.ConnectAsync("fixture-token", true, null, CancellationToken.None).ConfigureAwait(false);
        var connection = fixture.Service.State.Connections.Single().Connection.Id;
        var selection = new WorkspaceRemoteSelection(fixture.Service.State.Root!, "repo", "origin", fixture.RemoteFullName);
        fixture.RemoteFullName = "other/repo";
        await Assert.That(() => fixture.Service.RegisterAsync(fixture.Checkout, "origin", connection, false,
            CancellationToken.None, selection)).Throws<InvalidOperationException>();
        await Assert.That(fixture.Service.State.Projects.Count).IsEqualTo(0);
        await Assert.That(fixture.FirstRequestedRepository).IsNull();
    }

    [Test]
    public async Task CanonicalWorkspaceAcceptsCheckoutReachedThroughPlatformPathAliasAsync()
    {
        using var fixture = new WorkspaceFixture();
        var root = DevAgents.Application.Workspaces.WorkspacePaths.Resolve(fixture.Root, ".");
        var relative = DevAgents.Application.Workspaces.WorkspacePaths.GetRelative(root, fixture.Checkout);
        await Assert.That(relative).IsEqualTo("repo");
    }

    [Test]
    public async Task OpeningRecoversEveryProjectBoundToRemovedConnectionWithoutSelectingProjectsAsync()
    {
        using var fixture = new WorkspaceFixture()
        {
            DiscoveredCheckouts =
            [
                new("repo", [new("origin", "owner/repo"),]),
                new("other", [new("origin", "owner/other"),]),
            ],
        };
        fixture.RepositoryByName = (name, _) => fixture.Repository with
        {
            Id = name == "owner/repo" ? 42 : 43,
            FullName = name,
            Description = name,
        };
        fixture.RepositoryById = id => fixture.RepositoryByName(id == 42 ? "owner/repo" : "owner/other", "");
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.ConnectAsync("old-token", true, null, CancellationToken.None).ConfigureAwait(false);
        var prior = fixture.Service.State.Projects.Select(project => project.Registration).ToArray();
        await Assert.That(prior.Length).IsEqualTo(2);
        var removed = prior[0].ConnectionId;
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.RemoveConnectionAsync(removed, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.ConnectAsync("new-token", true, null, CancellationToken.None).ConfigureAwait(false);
        var replacement = fixture.Service.State.Connections.Single().Connection.Id;
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.DiscoverAsync(CancellationToken.None).ConfigureAwait(false);
        var recovered = fixture.Service.State.Projects;
        await Assert.That(recovered.Select(project => project.Registration.ProjectStateId))
            .IsEquivalentTo(prior.Select(project => project.ProjectStateId));
        await Assert.That(recovered.All(project => project.Registration.ConnectionId == replacement
            && project.Issues.State == IssueSyncState.Fresh && project.Issues.Issues.Count > 0
            && project.Presentation?.Description == project.Registration.LastKnownFullName)).IsTrue();
    }

    [Test]
    public async Task BackgroundAttachmentPublishesAllRepositoryDescriptionsBeforeInitialIssueReadsAsync()
    {
        using var fixture = new WorkspaceFixture()
        {
            DiscoveredCheckouts =
            [
                new("repo", [new("origin", "owner/repo"),]),
                new("other", [new("origin", "owner/other"),]),
            ],
        };
        fixture.RepositoryByName = (name, _) => fixture.Repository with
        {
            Id = name == "owner/repo" ? 42 : 43,
            FullName = name,
            Description = name,
            AvatarUrl = new("https://example.com/avatar.png"),
        };
        fixture.RepositoryById = id => fixture.RepositoryByName(id == 42 ? "owner/repo" : "owner/other", "");
        fixture.RepositoryAvatar = new byte[] { 1, 2, 3, };
        fixture.IssueGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await fixture.Service.ConnectAsync("test-token", true, null, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        try
        {
            await fixture.IssueStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await Assert.That(fixture.Service.State.Projects.Count).IsEqualTo(2);
            await Assert.That(fixture.Service.State.Projects.All(project => project.Presentation?.Description
                == project.Registration.LastKnownFullName)).IsTrue();
        }
        finally
        {
            fixture.IssueGate.TrySetResult();
            await fixture.Service.RefreshDueAsync(CancellationToken.None).ConfigureAwait(false);
        }

        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        var before = fixture.AccountVerificationReads;
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.RefreshDueAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.AccountVerificationReads - before).IsEqualTo(1);
        await Assert.That(fixture.Service.State.Projects.All(project => project.Issues.State == IssueSyncState.Fresh)).IsTrue();
    }

    [Test]
    public async Task OpeningWorkspaceFinishesBeforeIssueSynchronizationAsync()
    {
        using var fixture = new WorkspaceFixture();
        fixture.Repository = fixture.Repository with { Description = "Metadata before Issues", };
        await fixture.RegisterAsync().ConfigureAwait(false);
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.IssueGate = gate;
        fixture.IssueStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await fixture.IssueStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await Assert.That(fixture.Service.State.Projects.Count).IsEqualTo(1);
        await Assert.That(fixture.Service.State.Projects[0].Issues.State).IsEqualTo(IssueSyncState.Pending);
        await Assert.That(fixture.Service.State.Projects[0].Presentation?.Description).IsEqualTo("Metadata before Issues");

        gate.TrySetResult();
        await fixture.Service.RefreshDueAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.Service.State.Projects[0].Issues.State).IsEqualTo(IssueSyncState.Fresh);
        await Assert.That(fixture.ChoiceReads).IsEqualTo(0);
        await Assert.That(fixture.Service.State.Projects[0].Issues.Choices.Labels.Single().Name).IsEqualTo("bug");
        await Assert.That(fixture.Service.State.Projects[0].Issues.Choices.Assignees.Single().Login).IsEqualTo("owner");
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task ReopeningWorkspaceHydratesCachedObservationsBeforeNetworkRefreshAsync()
    {
        using var fixture = new WorkspaceFixture();
        fixture.Repository = fixture.Repository with
        {
            Description = "Cached repository metadata",
            AvatarUrl = new("https://example.com/avatar.png"),
        };
        fixture.RepositoryAvatar = new byte[] { 1, 2, 3, };
        var native = fixture.Issues.Single() with
        {
            CreatedAt = DateTimeOffset.UnixEpoch,
            Fields = [new(21, "Priority", "single_select", "Medium", "yellow"),],
        };
        fixture.Issues = [native,];
        var originalAvatar = fixture.RepositoryAvatar;
        var cacheDir = Path.Combine(fixture.Root, "cache");
        using var cache = new DevAgents.Infrastructure.Workspaces.WorkspaceCacheStore(cacheDir);
        using var service = new WorkspaceService(
            fixture.Store,
            fixture, [fixture, fixture.GitLabProvider,], fixture, fixture,
            NullLogger<WorkspaceService>.Instance, fixture.CatalogStore, cache);

        await service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await service.ConnectAsync("test-token", true, null, CancellationToken.None).ConfigureAwait(false);
        var identity = await service.RegisterAsync(fixture.Checkout, "origin",
            service.State.Connections[0].Connection.Id, false, CancellationToken.None).ConfigureAwait(false);
        await service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        var avatarDeadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (service.State.Projects[0].Presentation?.Avatar is null && DateTimeOffset.UtcNow < avatarDeadline)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }

        await Assert.That(service.State.Projects[0].Presentation?.Avatar).IsNotNull();
        await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.IssueGate = gate;
        fixture.IssueStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.RepositoryAvatar = new byte[] { 4, 5, 6, };
        fixture.RepositoryAvatarGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.DiscoveryStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.DiscoveryGate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        var reopening = service.OpenAsync(fixture.Root, CancellationToken.None);
        try
        {
            await fixture.DiscoveryStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            var preview = service.State.Projects.Single();
            await Assert.That(preview.IsStartupPreview).IsTrue();
            await Assert.That(service.State.Manifest).IsNull();
            await Assert.That(preview.Presentation?.Avatar?.ToArray()).IsEquivalentTo(originalAvatar);
            await Assert.That(preview.Issues.Issues.Count).IsEqualTo(1);
            await Assert.That(preview.Issues.Issues[0].Issue.Fields).IsEquivalentTo(native.Fields);
            await Assert.That(preview.Issues.Issues[0].Issue.CreatedAt).IsEqualTo(native.CreatedAt);
        }
        finally
        {
            fixture.DiscoveryGate.TrySetResult();
        }

        await reopening.ConfigureAwait(false);
        var hydrated = service.State.Projects[0];
        await Assert.That(hydrated.IsStartupPreview).IsFalse();
        await Assert.That(hydrated.Guidance).IsNotNull();
        await Assert.That(hydrated.Guidance!.RevisionAvailable).IsTrue();
        await Assert.That(hydrated.Issues.State).IsEqualTo(IssueSyncState.Stale);
        await Assert.That(hydrated.Issues.Issues.Count).IsEqualTo(1);
        await Assert.That(hydrated.Issues.Issues[0].Issue.Title).IsEqualTo("Work");
        await Assert.That(hydrated.Presentation?.Description).IsEqualTo("Cached repository metadata");
        await Assert.That(hydrated.Presentation?.Avatar?.ToArray()).IsEquivalentTo(originalAvatar);

        fixture.RepositoryAvatarGate.TrySetResult();
        gate.TrySetResult();
        await service.RefreshDueAsync(CancellationToken.None).ConfigureAwait(false);
        avatarDeadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (service.State.Projects[0].Presentation?.Avatar?.Span.SequenceEqual(fixture.RepositoryAvatar) != true
            && DateTimeOffset.UtcNow < avatarDeadline)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }

        await Assert.That(service.State.Projects[0].Presentation?.Avatar?.ToArray()).IsEquivalentTo(fixture.RepositoryAvatar);
        await Assert.That(service.State.Projects[0].Issues.State).IsEqualTo(IssueSyncState.Fresh);
        await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task CatalogSynchronizationClampsPastDueNextSynchronizationAtToPreviewCooldownAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var root = fixture.Service.State.Root!;
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);

        // When sync fails or returns stale due time, SynchronizeCatalogAsync must still schedule a future cooldown.
        fixture.Failure = new("Temporary failure.", false, true);
        var before = DateTimeOffset.UtcNow;
        var preview = await fixture.Service.SynchronizeCatalogAsync(root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(preview.NextSynchronizationAt).IsNotNull();
        await Assert.That(preview.NextSynchronizationAt > before).IsTrue();
    }
}