using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Tests;

internal sealed class WorkspaceOpeningTests
{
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
            .IsEqualTo(TedToolkit.DevAgents.Application.Workspaces.WorkspacePaths.Resolve(fixture.Root, "."));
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
        var root = TedToolkit.DevAgents.Application.Workspaces.WorkspacePaths.Resolve(fixture.Root, ".");
        var relative = TedToolkit.DevAgents.Application.Workspaces.WorkspacePaths.GetRelative(root, fixture.Checkout);
        await Assert.That(relative).IsEqualTo("repo");
    }
}