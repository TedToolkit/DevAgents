// -----------------------------------------------------------------------
// <copyright file="ClaimTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Connections;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Infrastructure.Connections;

namespace DevAgents.Tests.ConnectionCatalogStoreTests;

internal sealed class ClaimTests
{
    [Test]
    public async Task LocalReadersQueueAcrossServicesWithoutSpendingTheExternalLockTimeoutAsync()
    {
        using var workspace = new WorkspaceFixture();
        var options = new Application.Contracts.Options.FileLockOptions() { LockTimeout = TimeSpan.Zero, };
        var prepare = new ConnectionService(workspace.CatalogStore, workspace, [], null, fileLockOptions: options);
        var chat = new ConnectionService(workspace.CatalogStore, workspace, [], null, fileLockOptions: options);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Task<IConnectionCatalogClaim> pending;
        var first = await prepare.ClaimAsync(timeout.Token).ConfigureAwait(false);
        await using (first.ConfigureAwait(false))
        {
            using var cancel = new CancellationTokenSource();
            var cancelled = chat.ClaimAsync(cancel.Token);
            await cancel.CancelAsync().ConfigureAwait(false);
            await Assert.That(() => cancelled).Throws<OperationCanceledException>();
            pending = chat.ClaimAsync(timeout.Token);
            await Assert.That(pending.IsCompleted).IsFalse();
            await Assert.That(await chat.TryClaimAsync(timeout.Token).ConfigureAwait(false)).IsNull();
        }

        var second = await pending.ConfigureAwait(false);
        await second.DisposeAsync().ConfigureAwait(false);
        var external = await new ConnectionCatalogStore(workspace.CatalogPath).ClaimAsync(timeout.Token).ConfigureAwait(false);
        await using (external.ConfigureAwait(false))
        {
            await Assert.That(() => chat.ClaimAsync(timeout.Token)).Throws<IOException>();
        }

        var recovered = await chat.ClaimAsync(timeout.Token).ConfigureAwait(false);
        await recovered.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Competing store instances cannot overwrite a catalog while another process owns its write claim.
    /// </summary>
    [Test]
    public async Task SerializesWritersAcrossStoreInstancesAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "devagents-catalog-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(root, "connections.json");
        var connection = new CatalogConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), 42,
            "owner", "GitHub", Guid.NewGuid());
        try
        {
            var first = new ConnectionCatalogStore(path);
            var second = new ConnectionCatalogStore(path);
            var firstClaim = await first.ClaimAsync(CancellationToken.None).ConfigureAwait(false);
            await using (firstClaim.ConfigureAwait(false))
            {
                await Assert.That(() => second.ClaimAsync(CancellationToken.None)).Throws<IOException>();
                await firstClaim.WriteAsync(firstClaim.Catalog with { Connections = [connection,], }, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            var secondClaim = await second.ClaimAsync(CancellationToken.None).ConfigureAwait(false);
            await using (secondClaim.ConfigureAwait(false))
            {
                var unrelated = connection with { Id = Guid.NewGuid(), CredentialId = Guid.NewGuid(), DisplayName = "Other", };
                var changed = secondClaim.Catalog with { Connections = [.. secondClaim.Catalog.Connections, unrelated,], };
                using var cancelled = new CancellationTokenSource();
                await cancelled.CancelAsync().ConfigureAwait(false);
                await Assert.That(() => secondClaim.WriteAsync(changed, cancelled.Token)).Throws<OperationCanceledException>();
                await secondClaim.WriteAsync(changed, CancellationToken.None).ConfigureAwait(false);
            }

            var retained = await first.ReadAsync(CancellationToken.None).ConfigureAwait(false);
            await Assert.That(retained.Revision).IsEqualTo(2);
            await Assert.That(retained.Connections.Length).IsEqualTo(2);
            await Assert.That(retained.Connections[0]).IsEqualTo(connection);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    /// <summary>
    /// A claim publishes one revision at a time, retains an immutable snapshot and releases its file lock only after completion.
    /// </summary>
    [Test]
    public async Task CoordinatesConcurrentWriteAndDisposalAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "devagents-catalog-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(root, "connections.json");
        var connection = new CatalogConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), 42,
            "owner", "GitHub", Guid.NewGuid());
        try
        {
            var store = new ConnectionCatalogStore(path);
            var claim = await store.ClaimAsync(CancellationToken.None).ConfigureAwait(false);
            await using var claimLifetime = claim.ConfigureAwait(false);
            var source = new List<CatalogConnection>() { connection, };
            var initial = claim.Catalog;
            var write = claim.WriteAsync(initial with { Connections = [.. source,], }, CancellationToken.None);
            source.Clear();
            await Assert.That(() => claim.WriteAsync(initial, CancellationToken.None)).Throws<InvalidOperationException>();
            await claim.DisposeAsync().ConfigureAwait(false);
            await write.ConfigureAwait(false);
            await Assert.That(() => claim.WriteAsync(initial, CancellationToken.None)).Throws<ObjectDisposedException>();

            var nextClaim = await new ConnectionCatalogStore(path).ClaimAsync(CancellationToken.None).ConfigureAwait(false);
            await using (nextClaim.ConfigureAwait(false))
            {
                await Assert.That(nextClaim.Catalog.Connections.Single()).IsEqualTo(connection);
                await Assert.That(nextClaim.Catalog.Revision).IsEqualTo(1);
            }
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    /// <summary>
    /// Removal is durable and an older writer cannot restore the removed identity or erase its tombstone.
    /// </summary>
    [Test]
    public async Task RejectsStaleAndResurrectingWritesAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "devagents-catalog-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(root, "connections.json");
        var connection = new CatalogConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), 42,
            "owner", "GitHub", Guid.NewGuid());
        try
        {
            var firstStore = new ConnectionCatalogStore(path);
            var secondStore = new ConnectionCatalogStore(path);
            var first = await firstStore.ClaimAsync(CancellationToken.None).ConfigureAwait(false);
            await using (first.ConfigureAwait(false))
            {
                var initial = first.Catalog;
                await first.WriteAsync(initial with { Connections = [connection,], }, CancellationToken.None).ConfigureAwait(false);
                await Assert.That(() => first.WriteAsync(initial, CancellationToken.None)).Throws<InvalidOperationException>();
            }

            var stale = await secondStore.ReadAsync(CancellationToken.None).ConfigureAwait(false);
            var second = await firstStore.ClaimAsync(CancellationToken.None).ConfigureAwait(false);
            await using (second.ConfigureAwait(false))
            {
                await second.WriteAsync(second.Catalog with { Connections = [], RemovedConnectionIds = [connection.Id,], },
                    CancellationToken.None).ConfigureAwait(false);
            }

            var current = await secondStore.ClaimAsync(CancellationToken.None).ConfigureAwait(false);
            await using (current.ConfigureAwait(false))
            {
                await Assert.That(() => current.WriteAsync(stale, CancellationToken.None)).Throws<InvalidOperationException>();
                await Assert.That(() => current.WriteAsync(current.Catalog with { Connections = [connection,], }, CancellationToken.None))
                    .Throws<InvalidDataException>();
                await Assert.That(() => current.WriteAsync(current.Catalog with { RemovedConnectionIds = [], }, CancellationToken.None))
                    .Throws<InvalidOperationException>();
            }

            var retained = await firstStore.ReadAsync(CancellationToken.None).ConfigureAwait(false);
            await Assert.That(retained.Revision).IsEqualTo(2);
            await Assert.That(retained.Connections).IsEmpty();
            await Assert.That(retained.RemovedConnectionIds.Single()).IsEqualTo(connection.Id);
            await Assert.That(retained.RetiredCredentialIds.Single()).IsEqualTo(connection.CredentialId);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    /// <summary>
    /// Allows renaming and a new credential reference while rejecting reuse of one identity for another account.
    /// </summary>
    [Test]
    public async Task PreservesLogicalAuthorityDuringCatalogUpdatesAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "devagents-catalog-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(root, "connections.json");
        var connection = new CatalogConnection(Guid.NewGuid(), RepositoryPlatform.GitLab, new Uri("https://git.example.com/api/v4/"),
            42, "owner", "Work", Guid.NewGuid());
        try
        {
            var store = new ConnectionCatalogStore(path);
            var claim = await store.ClaimAsync(CancellationToken.None).ConfigureAwait(false);
            await using (claim.ConfigureAwait(false))
            {
                await claim.WriteAsync(claim.Catalog with { Connections = [connection,], }, CancellationToken.None).ConfigureAwait(false);
                var replacement = connection with { DisplayName = "Work (read only)", CredentialId = Guid.NewGuid(), };
                await claim.WriteAsync(claim.Catalog with { Connections = [replacement,], }, CancellationToken.None).ConfigureAwait(false);
                await Assert.That(() => claim.WriteAsync(claim.Catalog with
                { Connections = [replacement with { AccountId = 99, },], }, CancellationToken.None))
                    .Throws<InvalidOperationException>();
                await Assert.That(() => claim.WriteAsync(claim.Catalog with
                { Connections = [replacement with { ApiBaseUri = new("https://other.example.com/api/v4/"), },], },
                    CancellationToken.None)).Throws<InvalidOperationException>();

                var other = replacement with { Id = Guid.NewGuid(), };
                await Assert.That(() => claim.WriteAsync(claim.Catalog with { Connections = [replacement, other,], },
                    CancellationToken.None)).Throws<InvalidDataException>();
                await Assert.That(() => claim.WriteAsync(claim.Catalog with
                { Connections = [other,], RemovedConnectionIds = [connection.Id,], }, CancellationToken.None))
                    .Throws<InvalidOperationException>();
                await Assert.That(() => claim.WriteAsync(claim.Catalog with { Connections = [connection,], }, CancellationToken.None))
                    .Throws<InvalidDataException>();
                await Assert.That(claim.Catalog.Connections.Single()).IsEqualTo(replacement);
            }

            var reopened = await new ConnectionCatalogStore(path).ReadAsync(CancellationToken.None).ConfigureAwait(false);
            await Assert.That(reopened.Revision).IsEqualTo(2);
            await Assert.That(reopened.Connections.Single().Id).IsEqualTo(connection.Id);
            await Assert.That(reopened.Connections.Single().CredentialId).IsNotEqualTo(connection.CredentialId);
            await Assert.That(reopened.RetiredCredentialIds.Single()).IsEqualTo(connection.CredentialId);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }
}