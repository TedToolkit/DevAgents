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
    public async Task CanonicalWorkspaceAcceptsCheckoutReachedThroughPlatformPathAliasAsync()
    {
        using var fixture = new WorkspaceFixture();
        var root = TedToolkit.DevAgents.Application.Workspaces.WorkspacePaths.Resolve(fixture.Root, ".");
        var relative = TedToolkit.DevAgents.Application.Workspaces.WorkspacePaths.GetRelative(root, fixture.Checkout);
        await Assert.That(relative).IsEqualTo("repo");
    }
}