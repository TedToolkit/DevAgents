// -----------------------------------------------------------------------
// <copyright file="ApplicationConnectionsTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;
using DevAgents.Application.Workspaces;

using Microsoft.Extensions.Logging.Abstractions;

namespace DevAgents.Tests;

internal sealed class ApplicationConnectionsTests
{
    /// <summary>
    /// An installation-wide catalog can be managed without a Workspace and reused by independent Workspace services.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task SharesConnectionsAcrossWorkspacesAndRepairsRemovalAsync()
    {
        using var fixture = new WorkspaceFixture();
        var service = fixture.Service;
        var secondRoot = Path.Combine(fixture.Root, "second");
        var secondCheckout = Path.Combine(secondRoot, "repo");
        Directory.CreateDirectory(secondCheckout);

        await service.ConnectAsync("first-token", true, null, CancellationToken.None, displayName: "Personal")
            .ConfigureAwait(false);
        await Assert.That(service.State.Root).IsNull();
        var first = service.State.Connections.Single().Connection.Id;
        await service.RenameConnectionAsync(first, "Personal renamed", CancellationToken.None).ConfigureAwait(false);
        await service.ConnectAsync("other-scope", true, null, CancellationToken.None, displayName: "Other scope")
            .ConfigureAwait(false);
        var other = service.State.Connections.Single(item => item.Connection.Id != first).Connection.Id;

        await fixture.InspectAsync(fixture.Checkout, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await service.OpenAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var identity = await service.RegisterAsync(fixture.Checkout, "origin", first, false, CancellationToken.None).ConfigureAwait(false);
        using var second = new WorkspaceService(fixture.Store, fixture, [fixture, fixture.GitLabProvider,],
            fixture, fixture, NullLogger<WorkspaceService>.Instance, fixture.CatalogStore);
        await second.OpenAsync(secondRoot, CancellationToken.None).ConfigureAwait(false);
        await second.RegisterAsync(secondCheckout, "origin", first, false, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(second.State.Connections.Single(item => item.Connection.Id == first).DisplayName).IsEqualTo("Personal renamed");
        await Assert.That(second.State.Projects.Single().Registration.ConnectionId).IsEqualTo(first);
        await Assert.That(second.State.Projects.Single().Registration.ConnectionAccountId).IsEqualTo(fixture.AccountId);

        await service.RemoveConnectionAsync(first, CancellationToken.None).ConfigureAwait(false);
        await Task.WhenAll(second.DiscoverAsync(CancellationToken.None), service.DiscoverAsync(CancellationToken.None))
            .ConfigureAwait(false);
        await Assert.That(second.State.Projects.Single().Registration.Identity).IsEqualTo(identity);
        await Assert.That(second.State.Projects.Single().Registration.ConnectionId).IsEqualTo(other);
        await Assert.That(second.State.Projects.Single().Issues.State).IsEqualTo(IssueSyncState.Fresh);
        await Assert.That(service.State.Projects.Single().Registration.ConnectionId).IsEqualTo(other);

        var manifest = await File.ReadAllTextAsync(Path.Combine(secondCheckout, ".devagents", "project.json")).ConfigureAwait(false);
        await Assert.That(manifest.Contains("\"connections\"", StringComparison.Ordinal)).IsFalse();
        await Assert.That(manifest.Contains("other-scope", StringComparison.Ordinal)).IsFalse();
        var local = await fixture.CatalogStore.ReadAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(local.RemovedConnectionIds.Contains(first)).IsTrue();
        await second.CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// A legacy GitHub-only vault entry migrates with its native account and portable Project identity, without duplicating the Connection.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task MigratesTrustedLegacyConnectionAndKeepsProjectIdentityAsync()
    {
        using var fixture = new WorkspaceFixture();
        var connection = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, new Uri("https://api.github.com/"),
            fixture.AccountId, "owner");
        var identity = new RepositoryIdentity(connection.Provider, connection.ApiBaseUri, fixture.Repository.Id);
        var project = new ProjectRegistration(identity, connection.Id, fixture.Repository.OwnerId, fixture.Repository.FullName,
            fixture.Repository.DefaultBranch, "repo", "origin", "main", IssueIntakeRule.Default, 30);
        var workspaceId = Guid.NewGuid();
        var old = new WorkspaceManifest(1, workspaceId, [project,], [connection,]);
        await fixture.WriteLegacyManifestAsync(old, CancellationToken.None).ConfigureAwait(false);
        fixture.StoreLegacyGitHubToken(connection.Id, "legacy-token");

        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);

        var migrated = (await fixture.Store.ReadAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false))!.Manifest;
        await Assert.That(migrated.SchemaVersion).IsEqualTo(2);
        await Assert.That(migrated.Projects.Single().ProjectStateId).IsEqualTo(workspaceId);
        await Assert.That(migrated.Connections).IsNull();
        var retained = migrated.Projects.Single();
        await Assert.That(retained).IsEqualTo(project with
        {
            ConnectionAccountId = fixture.AccountId,
            ProjectStateId = workspaceId,
            Intake = IssueIntakeRule.Default,
            TargetBranchOverride = null,
        });
        await Assert.That(retained.Intake).IsEqualTo(IssueIntakeRule.Default);
        var catalog = await fixture.CatalogStore.ReadAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(catalog.Connections.Single().Id).IsEqualTo(connection.Id);
        await Assert.That(catalog.Connections.Single().CredentialId).IsNotEqualTo(connection.Id);
        await Assert.That(fixture.Service.State.Projects.Single().Issues.State).IsEqualTo(IssueSyncState.Fresh);

        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That((await fixture.CatalogStore.ReadAsync(CancellationToken.None).ConfigureAwait(false)).Connections.Length)
            .IsEqualTo(1);
    }

    /// <summary>
    /// Ambiguous credentials, removed Connections and an unavailable vault leave the legacy Project repairable without token reuse.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    [Arguments("ambiguous")]
    [Arguments("removed")]
    [Arguments("unavailable")]
    public async Task LegacyUnavailabilityPreservesDisconnectedRegistrationAsync(string scenario)
    {
        using var fixture = new WorkspaceFixture();
        var connection = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, new Uri("https://api.github.com/"),
            fixture.AccountId, "owner");
        if (scenario == "removed")
        {
            await fixture.Service.ConnectAsync("old", true, null, CancellationToken.None).ConfigureAwait(false);
            connection = fixture.Service.State.Connections.Single().Connection;
            await fixture.Service.RemoveConnectionAsync(connection.Id, CancellationToken.None).ConfigureAwait(false);
        }
        else if (scenario == "ambiguous")
        {
            await fixture.SaveAsync(connection.Id, "generic", false, CancellationToken.None).ConfigureAwait(false);
        }

        fixture.StoreLegacyGitHubToken(connection.Id, "trusted-old");
        fixture.RejectCredentialSave = scenario == "unavailable";
        var identity = new RepositoryIdentity(connection.Provider, connection.ApiBaseUri, fixture.Repository.Id);
        var project = new ProjectRegistration(identity, connection.Id, fixture.Repository.OwnerId, fixture.Repository.FullName,
            fixture.Repository.DefaultBranch, "repo", "origin", null, IssueIntakeRule.Default, 60);
        await fixture.WriteLegacyManifestAsync(new(1, Guid.NewGuid(), [project,], [connection,]), CancellationToken.None)
            .ConfigureAwait(false);
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.Service.State.Connections).IsEmpty();
        await Assert.That(fixture.Service.State.Projects.Single().Registration.ConnectionId).IsEqualTo(connection.Id);
        await Assert.That(fixture.Service.State.Projects.Single().Issues.State).IsEqualTo(IssueSyncState.Disconnected);
        await Assert.That(fixture.Reads).IsEqualTo(0);
    }

    /// <summary>
    /// Background registration chooses the first accessible compatible account and preserves explicit account changes.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task MultipleCompatibleConnectionsChooseFirstAccessibleAsync(bool denyFirst)
    {
        using var fixture = new WorkspaceFixture() { DiscoverCheckout = true, };
        await fixture.Service.ConnectAsync("personal", true, null, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.ConnectAsync("organization", true, null, CancellationToken.None).ConfigureAwait(false);
        var connections = fixture.Service.State.Connections;
        var first = connections[0].Connection;
        var credential = (await fixture.CatalogStore.ReadAsync(CancellationToken.None).ConfigureAwait(false))
            .Connections.Single(item => item.Id == first.Id);
        var firstToken = (await fixture.ReadAsync(credential.CredentialId, CancellationToken.None).ConfigureAwait(false))!.Token;
        fixture.RepositoryByName = (_, token) => denyFirst && token == firstToken
            ? throw new ProviderReadException("Controlled access denied.", false, false) : fixture.Repository;
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.DiscoverAsync(CancellationToken.None).ConfigureAwait(false);
        var original = fixture.Service.State.Projects.Single().Registration;
        var expected = connections[denyFirst ? 1 : 0].Connection;
        await Assert.That(original.ConnectionId).IsEqualTo(expected.Id);
        var group = new WorkspaceSettingsScope(fixture.Root, first.Provider,
            RepositoryIdentity.ServerLabel(first.Provider, first.ApiBaseUri), "owner");
        var defaults = await fixture.Service.ReadScopeSettingsAsync(group, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(defaults.Effective.ConnectionId).IsEqualTo(first.Id);
        await Assert.That(defaults.Overrides.ConnectionId).IsNull();
        await fixture.Service.UpdateScopeSettingsAsync(group, new(120), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.Service.State.Projects.Single().Registration.ConnectionId).IsEqualTo(expected.Id);
        var alternative = connections[denyFirst ? 0 : 1].Connection;
        fixture.RepositoryReadFailure = new("Controlled access denied.", false, false);
        await Assert.That(() => fixture.Service.UpdateSettingsAsync(original with
        {
            ConnectionId = alternative.Id,
            ConnectionAccountId = alternative.AccountId,
        }, CancellationToken.None)).Throws<ProviderReadException>();
        await Assert.That(fixture.Service.State.Projects.Single().Registration.ConnectionId).IsEqualTo(expected.Id);
    }

    /// <summary>
    /// A credential change invalidates its linked Projects while leaving another Connection's current observations intact.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task RotationPreservesUnrelatedProjectObservationsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var first = await fixture.RegisterAsync().ConfigureAwait(false);
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.OpenAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var rotated = fixture.Service.State.Connections.Single().Connection.Id;
        await fixture.Service.ConnectAsync("other", true, null, CancellationToken.None).ConfigureAwait(false);
        var unrelated = fixture.Service.State.Connections.Single(item => item.Connection.Id != rotated).Connection.Id;
        var root = Path.Combine(fixture.Root, "other");
        var checkout = Path.Combine(root, "repo");
        Directory.CreateDirectory(checkout);
        using var second = new WorkspaceService(fixture.Store, fixture, [fixture, fixture.GitLabProvider,],
            fixture, fixture, NullLogger<WorkspaceService>.Instance, fixture.CatalogStore);
        await second.OpenAsync(root, CancellationToken.None).ConfigureAwait(false);
        await second.RegisterAsync(checkout, "origin", unrelated, false, CancellationToken.None).ConfigureAwait(false);
        var observation = second.State.Projects.Single().Issues;
        await fixture.Service.ConnectAsync("rotated", true, rotated, CancellationToken.None).ConfigureAwait(false);
        await second.RefreshDueAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(second.State.Projects.Single().Issues).IsEqualTo(observation);
        await Assert.That(second.State.Projects.Single().Registration.ConnectionId).IsEqualTo(unrelated);
        await Assert.That(fixture.Service.State.Projects.Single().Registration.Identity).IsEqualTo(first);
        await second.CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// A copied legacy binding with a colliding ID and different account cannot use the local account until a deliberate rebind.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task RefusesConflictingAccountAndAcceptsExplicitRebindingAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.Service.ConnectAsync("local-token", true, null, CancellationToken.None).ConfigureAwait(false);
        var local = fixture.Service.State.Connections.Single().Connection;
        var foreign = local with { AccountId = 999, };
        var identity = new RepositoryIdentity(foreign.Provider, foreign.ApiBaseUri, fixture.Repository.Id);
        var project = new ProjectRegistration(identity, foreign.Id, fixture.Repository.OwnerId, fixture.Repository.FullName,
            fixture.Repository.DefaultBranch, "repo", "origin", null, IssueIntakeRule.Default, 60);
        await fixture.WriteLegacyManifestAsync(new(1, Guid.NewGuid(), [project,], [foreign,]), CancellationToken.None)
            .ConfigureAwait(false);

        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        var registration = fixture.Service.State.Projects.Single().Registration;
        await Assert.That(registration.ConnectionAccountId).IsEqualTo(999);
        await Assert.That(fixture.Service.State.Projects.Single().Issues.State).IsEqualTo(IssueSyncState.Disconnected);
        await Assert.That(fixture.Reads).IsEqualTo(0);

        await Assert.That(() => fixture.Service.UpdateSettingsAsync(registration with { IssueSyncIntervalSeconds = 30, },
            CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(fixture.Reads).IsEqualTo(0);
        await fixture.Service.UpdateSettingsAsync(registration with { ConnectionAccountId = local.AccountId, }, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(fixture.Service.State.Projects.Single().Registration.ConnectionAccountId).IsEqualTo(fixture.AccountId);
        await Assert.That(fixture.Service.State.Projects.Single().Issues.State).IsEqualTo(IssueSyncState.Fresh);
    }

    /// <summary>
    /// A generic legacy vault entry cannot authorize a server chosen by the portable manifest.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task LeavesLegacyGitLabCredentialUnavailableUntilExplicitRebindingAsync()
    {
        using var fixture = new WorkspaceFixture(RepositoryPlatform.GitLab);
        var connection = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitLab,
            new Uri("https://git.example.com/api/v4/"), fixture.GitLabProvider.AccountId, "gitlab-user");
        var repository = fixture.GitLabProvider.Repository;
        var identity = new RepositoryIdentity(connection.Provider, connection.ApiBaseUri, repository.Id);
        var project = new ProjectRegistration(identity, connection.Id, repository.OwnerId, repository.FullName, repository.DefaultBranch,
            "repo", "origin", null, IssueIntakeRule.Default, 60);
        await fixture.SaveAsync(connection.Id, "unproven-token", false, CancellationToken.None).ConfigureAwait(false);
        await fixture.WriteLegacyManifestAsync(new(1, Guid.NewGuid(), [project,], [connection,]), CancellationToken.None)
            .ConfigureAwait(false);

        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.GitLabProvider.LastApiBaseUri).IsNull();
        await Assert.That(fixture.Service.State.Connections).IsEmpty();
        await Assert.That(fixture.Service.State.Projects.Single().Issues.State).IsEqualTo(IssueSyncState.Disconnected);
        await Assert.That(fixture.Service.State.Projects.Single().Registration.ConnectionId).IsEqualTo(connection.Id);

        await fixture.Service.ConnectAsync("explicit-token", true, null, CancellationToken.None, provider: RepositoryPlatform.GitLab,
            serverAddress: connection.ApiBaseUri.AbsoluteUri).ConfigureAwait(false);
        var selected = fixture.Service.State.Connections.Single().Connection;
        var registration = fixture.Service.State.Projects.Single().Registration;
        await fixture.Service.UpdateSettingsAsync(registration with { ConnectionId = selected.Id, }, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(fixture.Service.State.Projects.Single().Issues.State).IsEqualTo(IssueSyncState.Fresh);
    }

    /// <summary>
    /// Expiring and rejected OAuth access tokens renew without another device sign-in when a refresh token is available.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task RenewsGitHubAuthorizationWithoutInteractiveSignInAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        var connection = fixture.Service.State.Connections.Single().Connection.Id;
        fixture.DeviceCredential = new("first-oauth-token", false)
        { RefreshToken = "refresh-one", ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(30), };
        fixture.RefreshedCredential = new("second-oauth-token", false)
        { RefreshToken = "refresh-two", ExpiresAt = DateTimeOffset.UtcNow.AddHours(8), };

        await fixture.Service.SignInWithGitHubAsync(new Progress<GitHubDeviceSignInChallenge>(), true, connection, null,
            CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.CredentialRefreshCalls).IsEqualTo(1);
        await Assert.That(fixture.Service.State.Projects.Single().Issues.State).IsEqualTo(IssueSyncState.Fresh);
        var catalog = await fixture.CatalogStore.ReadAsync(CancellationToken.None).ConfigureAwait(false);
        var credential = await fixture.ReadAsync(catalog.Connections.Single().CredentialId, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(credential?.RefreshToken).IsEqualTo("refresh-two");

        fixture.RejectedAccountToken = "second-oauth-token";
        fixture.RefreshedCredential = new("third-oauth-token", false)
        { RefreshToken = "refresh-three", ExpiresAt = DateTimeOffset.UtcNow.AddHours(8), };
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.RefreshDueAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.CredentialRefreshCalls).IsEqualTo(2);
        await Assert.That(fixture.DeviceSignInCalls).IsEqualTo(1);
        await Assert.That(fixture.Service.State.Connections.Single().Connected).IsTrue();
        await Assert.That(fixture.Service.State.Projects.Single().Issues.State).IsEqualTo(IssueSyncState.Fresh);
    }

    [Test]
    public async Task RenewsAuthorizationInsideTaskAndChatAuthorityAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        var connection = fixture.Service.State.Connections.Single().Connection.Id;
        fixture.DeviceCredential = new("access-one", false)
        { RefreshToken = "refresh-one", ExpiresAt = DateTimeOffset.UtcNow.AddHours(8), };
        await fixture.Service.SignInWithGitHubAsync(new Progress<GitHubDeviceSignInChallenge>(), true, connection, null,
            CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);

        var registration = fixture.Service.State.Projects.Single().Registration;
        var scope = new ChatContext(registration.ProjectStateId, identity);
        var issue = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var context = await fixture.Service.CaptureTaskContextAsync(identity, [issue.Reference,], CancellationToken.None)
            .ConfigureAwait(false);
        fixture.RejectedAccountToken = "access-one";
        fixture.RefreshedCredential = new("access-two", false)
        { RefreshToken = "refresh-two", ExpiresAt = DateTimeOffset.UtcNow.AddHours(8), };
        var target = await fixture.Service.ReadTaskBranchAsync(context, context.Target.Branch, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(target.Revision).IsEqualTo(context.Target.Revision);

        fixture.RejectedAccountToken = "access-two";
        fixture.RefreshedCredential = new("access-three", false)
        { RefreshToken = "refresh-three", ExpiresAt = DateTimeOffset.UtcNow.AddHours(8), };
        var token = await fixture.Service.WithChatProjectAsync(scope, null, (_, access, _) => Task.FromResult(access),
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(token).IsEqualTo("access-three");
        await Assert.That(fixture.CredentialRefreshCalls).IsEqualTo(2);
        await Assert.That(fixture.DeviceSignInCalls).IsEqualTo(1);
        await Assert.That(() => fixture.Service.CheckAggregateChatTextAsync("Do not disclose refresh-three.", CancellationToken.None))
            .Throws<InvalidDataException>();
    }

    [Test]
    public async Task RenewalsRemainAvailableWhenRepositoryIssuesAreDisabledAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        var connection = fixture.Service.State.Connections.Single().Connection.Id;
        fixture.DeviceCredential = new("access-one", false)
        { RefreshToken = "refresh-one", ExpiresAt = DateTimeOffset.UtcNow.AddHours(8), };
        await fixture.Service.SignInWithGitHubAsync(new Progress<GitHubDeviceSignInChallenge>(), true, connection, null,
            CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        fixture.Repository = fixture.Repository with { HasIssues = false, };

        fixture.RejectedAccountToken = "access-one";
        fixture.RefreshedCredential = new("access-two", false)
        { RefreshToken = "refresh-two", ExpiresAt = DateTimeOffset.UtcNow.AddHours(8), };
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.RefreshDueAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.Service.State.Projects.Single().Issues.State).IsEqualTo(IssueSyncState.Unavailable);
        await Assert.That(fixture.Service.State.Connections.Single().Connected).IsTrue();

        fixture.RejectedAccountToken = "access-two";
        fixture.RefreshedCredential = new("access-three", false)
        { RefreshToken = "refresh-three", ExpiresAt = DateTimeOffset.UtcNow.AddHours(8), };
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.RefreshDueAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.CredentialRefreshCalls).IsEqualTo(2);
        await Assert.That(fixture.Service.State.Connections.Single().Connected).IsTrue();
        await Assert.That(fixture.Service.State.Projects.Single().Issues.State).IsEqualTo(IssueSyncState.Unavailable);
    }

    /// <summary>
    /// A rejected credential remains invalid across catalog reads until it is replaced by a successful reconnection.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task RejectedCredentialRemainsDisconnectedUntilAccountReconnectsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        var service = fixture.Service;
        var connection = service.State.Connections.Single().Connection.Id;
        await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        fixture.AccountVerificationFailure = new("GitHub could not read the signed-in account (HTTP 401).", true, false);

        var preview = await service.SynchronizeCatalogAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(preview.Projects.Single().Project.Issues.State).IsEqualTo(IssueSyncState.Disconnected);
        await Assert.That(preview.Projects.Single().Project.Issues.Diagnostic).Contains("HTTP 401");
        await service.LoadConnectionsAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(service.State.Connections.Single().Connected).IsFalse();
        await service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(service.State.Projects.Single().Issues.Diagnostic).Contains("Reconnect the GitHub account");
        await Assert.That(service.State.Connections.Single().Connected).IsFalse();

        fixture.AccountVerificationFailure = null;
        await service.ConnectAsync("replacement-token", true, connection, CancellationToken.None).ConfigureAwait(false);
        await service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(service.State.Connections.Single().Connected).IsTrue();
        await Assert.That(service.State.Projects.Single().Issues.State).IsEqualTo(IssueSyncState.Fresh);
    }

    /// <summary>
    /// A credential rotation during an independent Workspace refresh prevents the obsolete result from being published.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task DiscardsObsoleteCrossWorkspaceRefreshAfterRotationAsync()
    {
        using var fixture = new WorkspaceFixture();
        var service = fixture.Service;
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await service.OpenAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        var first = service.State.Connections.Single().Connection.Id;
        var secondRoot = Path.Combine(fixture.Root, "second");
        var checkout = Path.Combine(secondRoot, "repo");
        Directory.CreateDirectory(checkout);
        using var second = new WorkspaceService(fixture.Store, fixture, [fixture, fixture.GitLabProvider,],
            fixture, fixture, NullLogger<WorkspaceService>.Instance, fixture.CatalogStore);
        await second.OpenAsync(secondRoot, CancellationToken.None).ConfigureAwait(false);
        await second.RegisterAsync(checkout, "origin", first, false, CancellationToken.None).ConfigureAwait(false);

        fixture.IssueStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.IssueGate = gate;
        var refresh = second.RefreshAsync(identity, CancellationToken.None);
        try
        {
            await fixture.IssueStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            fixture.IssueGate = null;
            fixture.Issues = [];
            await service.ConnectAsync("rotated-token", true, first, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            gate.TrySetResult();
            await refresh.ConfigureAwait(false);
        }

        await Assert.That(second.State.Projects.Single().Issues.State).IsNotEqualTo(IssueSyncState.Fresh);
        await second.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(second.State.Projects.Single().Issues.State).IsEqualTo(IssueSyncState.Fresh);
        await Assert.That(second.State.Projects.Single().Issues.Issues).IsEmpty();
        await second.CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }
}