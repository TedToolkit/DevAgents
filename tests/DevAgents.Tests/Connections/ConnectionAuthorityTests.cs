// -----------------------------------------------------------------------
// <copyright file="ConnectionAuthorityTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Connections;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Workspaces;
using DevAgents.Infrastructure.Workspaces;

using Microsoft.Extensions.Logging.Abstractions;

namespace DevAgents.Tests;

internal sealed class ConnectionAuthorityTests
{
    [Test]
    public async Task WaitsForACompetingCatalogWriterBeforeRenamingAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var connectionId = fixture.Service.State.Connections.Single().Connection.Id;
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        var held = await fixture.CatalogStore.ClaimAsync(CancellationToken.None).ConfigureAwait(false);
        Task rename;
        await using (held.ConfigureAwait(false))
        {
            rename = fixture.Service.RenameConnectionAsync(connectionId, "Renamed", CancellationToken.None);
            await Task.Delay(100).ConfigureAwait(false);
            await Assert.That(rename.IsCompleted).IsFalse();
        }

        await rename.ConfigureAwait(false);
        await Assert.That(fixture.Service.State.Connections.Single().DisplayName).IsEqualTo("Renamed");
    }

    /// <summary>
    /// A failed vault write or catalog publication preserves the committed generation; a cleanup failure cannot revive it.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task RecoversCredentialAndRemovalPublicationFailuresAsync()
    {
        using var fixture = new WorkspaceFixture();
        var store = new ControlledCatalogStore(fixture.CatalogStore);
        using var service = new WorkspaceService(fixture.Store, fixture, [fixture,], fixture, fixture,
            NullLogger<WorkspaceService>.Instance, store,
            fileLockOptions: Microsoft.Extensions.Options.Options.Create(WorkspaceFixture.FastFileLockOptions));
        await service.ConnectAsync("original", true, null, CancellationToken.None).ConfigureAwait(false);
        var first = (await store.ReadAsync(CancellationToken.None).ConfigureAwait(false)).Connections.Single();

        fixture.RejectCredentialSave = true;
        await Assert.That(() => service.ConnectAsync("failed", false, first.Id, CancellationToken.None))
            .Throws<HostCredentialUnavailableException>();
        fixture.RejectCredentialSave = false;

        store.RejectWrites = true;
        await Assert.That(() => service.ConnectAsync("unpublished", true, first.Id, CancellationToken.None)).Throws<IOException>();
        await Assert.That(() => service.RemoveConnectionAsync(first.Id, CancellationToken.None)).Throws<IOException>();
        var retained = await store.ReadAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(retained.Connections.Single()).IsEqualTo(first);
        await Assert.That(fixture.CredentialCount).IsEqualTo(1);
        await Assert.That((await fixture.ReadAsync(first.CredentialId, CancellationToken.None).ConfigureAwait(false))!.Token)
            .IsEqualTo("original");

        store.RejectWrites = false;
        fixture.RejectCredentialDelete = true;
        await service.ConnectAsync("committed", true, first.Id, CancellationToken.None).ConfigureAwait(false);
        var rotated = await store.ReadAsync(CancellationToken.None).ConfigureAwait(false);
        var current = rotated.Connections.Single();
        await Assert.That(current.CredentialId).IsNotEqualTo(first.CredentialId);
        await Assert.That(rotated.RetiredCredentialIds.Contains(first.CredentialId)).IsTrue();
        await Assert.That(fixture.CredentialCount).IsEqualTo(2);

        await service.RemoveConnectionAsync(first.Id, CancellationToken.None).ConfigureAwait(false);
        var removed = await store.ReadAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(removed.Connections).IsEmpty();
        await Assert.That(removed.RemovedConnectionIds.Contains(first.Id)).IsTrue();
        await Assert.That(removed.RetiredCredentialIds.Contains(current.CredentialId)).IsTrue();
        await Assert.That(() => service.ConnectAsync("cannot-resurrect", true, first.Id, CancellationToken.None))
            .Throws<InvalidOperationException>();
    }

    /// <summary>
    /// A second service cannot rotate a credential while verified observations are being committed under its catalog claim.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task HoldsAuthorityThroughObservationPublicationAsync()
    {
        using var fixture = new WorkspaceFixture();
        var manifests = new ControlledManifestStore(fixture.Store);
        using var service = new WorkspaceService(manifests, fixture, [fixture,], fixture, fixture,
            NullLogger<WorkspaceService>.Instance, fixture.CatalogStore,
            fileLockOptions: Microsoft.Extensions.Options.Options.Create(WorkspaceFixture.FastFileLockOptions));
        await service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await service.ConnectAsync("original", true, null, CancellationToken.None).ConfigureAwait(false);
        var id = service.State.Connections.Single().Connection.Id;
        var project = await service.RegisterAsync(fixture.Checkout, "origin", id, false, CancellationToken.None).ConfigureAwait(false);

        fixture.Repository = fixture.Repository with { OwnerId = 234, };
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        manifests.WriteGate = gate;
        var refresh = service.RefreshAsync(project, CancellationToken.None);
        try
        {
            await manifests.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await Assert.That(() => fixture.Service.ConnectAsync("competing", true, id, CancellationToken.None)).Throws<IOException>();
        }
        finally
        {
            manifests.WriteGate = null;
            gate.TrySetResult();
            await refresh.ConfigureAwait(false);
        }

        await Assert.That(service.State.Projects.Single().Registration.LastKnownOwnerId).IsEqualTo(234);
        await fixture.Service.ConnectAsync("after-publication", true, id, CancellationToken.None).ConfigureAwait(false);
        await service.RefreshAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(service.State.Projects.Single().Issues.State).IsEqualTo(IssueSyncState.Fresh);
        await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// A failed repository-local publication can be retried while retaining the original history and Connection IDs.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task RetriesMigrationAfterManifestWriteFailureAsync()
    {
        using var fixture = new WorkspaceFixture();
        var connection = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, new Uri("https://api.github.com/"),
            fixture.AccountId, "owner");
        var identity = new RepositoryIdentity(connection.Provider, connection.ApiBaseUri, fixture.Repository.Id);
        var project = new ProjectRegistration(identity, connection.Id, fixture.Repository.OwnerId, fixture.Repository.FullName,
            fixture.Repository.DefaultBranch, "repo", "origin", null, IssueIntakeRule.Default, 60);
        var manifest = new WorkspaceManifest(1, Guid.NewGuid(), [project,], [connection,]);
        var source = await fixture.WriteLegacyManifestAsync(manifest, CancellationToken.None).ConfigureAwait(false);
        fixture.StoreLegacyGitHubToken(connection.Id, "legacy-token");
        var original = await File.ReadAllTextAsync(source).ConfigureAwait(false);
        var storage = Path.Combine(fixture.Checkout, ".devagents");
        Directory.CreateDirectory(storage);
        var ignore = Path.Combine(storage, ".gitignore");
        await File.WriteAllTextAsync(ignore, "incomplete").ConfigureAwait(false);
        await Assert.That(() => fixture.Service.OpenAsync(fixture.Root, CancellationToken.None)).Throws<InvalidDataException>();
        await Assert.That(await File.ReadAllTextAsync(source).ConfigureAwait(false)).IsEqualTo(original);
        await File.WriteAllTextAsync(ignore, "*").ConfigureAwait(false);
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        var migrated = (await fixture.Store.ReadAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false))!.Manifest;
        await Assert.That(migrated.SchemaVersion).IsEqualTo(2);
        await Assert.That(migrated.Projects.Single().ProjectStateId).IsEqualTo(manifest.WorkspaceId);
        await Assert.That(migrated.Projects.Single().ConnectionId).IsEqualTo(connection.Id);
        var imported = (await fixture.CatalogStore.ReadAsync(CancellationToken.None).ConfigureAwait(false)).Connections.Single();
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That((await fixture.CatalogStore.ReadAsync(CancellationToken.None).ConfigureAwait(false)).Connections.Single())
            .IsEqualTo(imported);
        await Assert.That(await File.ReadAllTextAsync(source).ConfigureAwait(false)).IsEqualTo(original);
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// Cached native observations remain unavailable after session loss and after replacing a credential generation.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task RefusesCachedObservationsAfterSessionLossAndRotationAsync()
    {
        using var fixture = new WorkspaceFixture();
        using var cache = new WorkspaceCacheStore(Path.Combine(fixture.Root, "cache"));
        using var service = new WorkspaceService(fixture.Store, fixture, [fixture,], fixture, fixture,
            NullLogger<WorkspaceService>.Instance, fixture.CatalogStore, cache,
            fileLockOptions: Microsoft.Extensions.Options.Options.Create(WorkspaceFixture.FastFileLockOptions));
        await service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await service.ConnectAsync("session-only", true, null, CancellationToken.None).ConfigureAwait(false);
        var id = service.State.Connections.Single().Connection.Id;
        var identity = await service.RegisterAsync(fixture.Checkout, "origin", id, false, CancellationToken.None).ConfigureAwait(false);
        var registration = service.State.Projects.Single().Registration;
        var catalog = await fixture.CatalogStore.ReadAsync(CancellationToken.None).ConfigureAwait(false);
        var credentialId = catalog.Connections.Single().CredentialId;
        await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        var cached = await cache.ReadAsync(fixture.Checkout, registration, credentialId, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(cached!.Issues.Issues).IsNotEmpty();

        var readGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.CredentialReadGate = readGate;
        var opening = service.OpenAsync(fixture.Root, CancellationToken.None);
        try
        {
            await fixture.CredentialReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await Assert.That(() => fixture.Service.ConnectAsync("competing", true, id, CancellationToken.None)).Throws<IOException>();
        }
        finally
        {
            fixture.CredentialReadGate = null;
            readGate.TrySetResult();
            await opening.ConfigureAwait(false);
        }

        await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        var competingClaim = await fixture.CatalogStore.ClaimAsync(CancellationToken.None).ConfigureAwait(false);
        await using (competingClaim.ConfigureAwait(false))
        {
            await service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(service.State.Projects.Single().Issues.Issues).IsEmpty();
        }

        await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);

        fixture.EndCredentialSessions();
        await service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(service.State.Projects.Single().Issues.State).IsEqualTo(IssueSyncState.Disconnected);
        await Assert.That(service.State.Projects.Single().Issues.Issues).IsEmpty();
        await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);

        await fixture.Service.ConnectAsync("replacement", true, id, CancellationToken.None).ConfigureAwait(false);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.IssueGate = gate;
        fixture.IssueStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
            await fixture.IssueStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await Assert.That(service.State.Projects.Single().Issues.Issues).IsEmpty();
            await Assert.That(service.State.Projects.Single().Guidance).IsNull();
        }
        finally
        {
            fixture.IssueGate = null;
            gate.TrySetResult();
        }

        await service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(service.State.Projects.Single().Issues.State).IsEqualTo(IssueSyncState.Fresh);
        await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// Rotating a Connection invalidates Task preparation even when the replacement token has the same string value.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task RejectsTaskAuthorityFromOldCredentialGenerationAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        var issue = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var context = await fixture.Service.CaptureTaskContextAsync(identity, [new(issue.Issue.Id, issue.Revision),],
            CancellationToken.None).ConfigureAwait(false);
        var connectionId = fixture.Service.State.Connections.Single().Connection.Id;

        using var second = new WorkspaceService(fixture.Store, fixture, [fixture,], fixture, fixture,
            NullLogger<WorkspaceService>.Instance, fixture.CatalogStore,
            fileLockOptions: Microsoft.Extensions.Options.Options.Create(WorkspaceFixture.FastFileLockOptions));
        await second.ConnectAsync("test-token", true, connectionId, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => fixture.Service.ReadTaskBranchAsync(context, "main", CancellationToken.None))
            .Throws<InvalidOperationException>();
        var committed = false;
        await Assert.That(() => fixture.Service.CommitTaskContextAsync(context, new Dictionary<string, string>(), _ =>
        {
            committed = true;
            return Task.CompletedTask;
        }, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(committed).IsFalse();
    }

    /// <summary>Prevents a Connection generation from changing during Chat credential validation.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task ChatTextValidationClaimsCurrentCatalogAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        var scope = new ChatContext(fixture.Service.State.Projects.Single().Registration.ProjectStateId, identity);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.CredentialReadGate = gate;
        var validation = fixture.Service.CheckChatTextAsync(scope, "Owner guidance", CancellationToken.None);
        try
        {
            await fixture.CredentialReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await Assert.That(async () =>
            {
                var competing = await fixture.CatalogStore.ClaimAsync(CancellationToken.None).ConfigureAwait(false);
                await competing.DisposeAsync().ConfigureAwait(false);
            }).Throws<IOException>();
        }
        finally
        {
            fixture.CredentialReadGate = null;
            gate.TrySetResult();
            await validation.ConfigureAwait(false);
        }
    }

    private sealed class ControlledCatalogStore(IConnectionCatalogStore inner) : IConnectionCatalogStore
    {
        public bool RejectWrites { get; set; }

        public Task<ConnectionCatalog> ReadAsync(CancellationToken cancellationToken)
        {
            return inner.ReadAsync(cancellationToken);
        }

        public async Task<IConnectionCatalogClaim> ClaimAsync(CancellationToken cancellationToken)
        {
            return new Claim(this, await inner.ClaimAsync(cancellationToken).ConfigureAwait(false));
        }

        private sealed class Claim(ControlledCatalogStore owner, IConnectionCatalogClaim inner) : IConnectionCatalogClaim
        {
            public ConnectionCatalog Catalog
            {
                get
                {
                    return inner.Catalog;
                }
            }

            public Task WriteAsync(ConnectionCatalog catalog, CancellationToken cancellationToken)
            {
                return owner.RejectWrites
                    ? Task.FromException(new IOException("Controlled catalog publication failure."))
                    : inner.WriteAsync(catalog, cancellationToken);
            }

            public ValueTask DisposeAsync()
            {
                return inner.DisposeAsync();
            }
        }
    }

    private sealed class ControlledManifestStore(WorkspaceManifestStore inner) : IWorkspaceManifestStore
    {
        public TaskCompletionSource? WriteGate { get; set; }

        public TaskCompletionSource WriteStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<WorkspaceDocument?> PreviewAsync(string root, CancellationToken cancellationToken)
        {
            return inner.PreviewAsync(root, cancellationToken);
        }

        public Task<WorkspaceDocument> OpenAsync(string root, CancellationToken cancellationToken)
        {
            return inner.OpenAsync(root, cancellationToken);
        }

        public Task<IAsyncDisposable> ClaimAsync(string root, CancellationToken cancellationToken)
        {
            return inner.ClaimAsync(root, cancellationToken);
        }

        public Task<WorkspaceDocument?> ReadAsync(string root, CancellationToken cancellationToken)
        {
            return inner.ReadAsync(root, cancellationToken);
        }

        public async Task<WorkspaceDocument> WriteAsync(string root, WorkspaceManifest manifest, string? expectedRevision,
            CancellationToken cancellationToken)
        {
            if (WriteGate is { } gate)
            {
                WriteStarted.TrySetResult();
                await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return await inner.WriteAsync(root, manifest, expectedRevision, cancellationToken).ConfigureAwait(false);
        }
    }
}