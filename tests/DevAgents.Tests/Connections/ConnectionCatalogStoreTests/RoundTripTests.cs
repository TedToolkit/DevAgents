// -----------------------------------------------------------------------
// <copyright file="RoundTripTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Nodes;

using DevAgents.Application.Connections;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Infrastructure.Connections;

namespace DevAgents.Tests.ConnectionCatalogStoreTests;

internal sealed class RoundTripTests
{
    /// <summary>
    /// Keeps independent connections for one account, multiple endpoints and removed identities in one local catalog.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task RetainsConnectionsAndRemovedIdsAcrossStoreInstancesAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "devagents-catalog-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(root, "connections.json");
        var github = new CatalogConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), 42,
            "owner", "GitHub personal", Guid.NewGuid());
        var otherScope = github with
        {
            Id = Guid.NewGuid(),
            DisplayName = "GitHub organization",
            CredentialId = Guid.NewGuid(),
            Profile = new("Owner", "AQID"),
        };
        var gitlab = new CatalogConnection(Guid.NewGuid(), RepositoryPlatform.GitLab, new Uri("https://git.example.com/gitlab/api/v4/"),
            42, "owner", "Work GitLab", Guid.NewGuid());
        var removedId = Guid.NewGuid();

        try
        {
            var store = new ConnectionCatalogStore(path);
            var empty = await store.ReadAsync(CancellationToken.None).ConfigureAwait(false);
            await Assert.That(empty.Revision).IsEqualTo(0);
            await Assert.That(empty.Connections).IsEmpty();

            var claim = await store.ClaimAsync(CancellationToken.None).ConfigureAwait(false);
            await using (claim.ConfigureAwait(false))
            {
                await claim.WriteAsync(claim.Catalog with
                {
                    Connections = [github, otherScope, gitlab,],
                    RemovedConnectionIds = [removedId,],
                }, CancellationToken.None).ConfigureAwait(false);
            }

            var firstRead = await store.ReadAsync(CancellationToken.None).ConfigureAwait(false);
            var secondRead = await store.ReadAsync(CancellationToken.None).ConfigureAwait(false);
            await Assert.That(ReferenceEquals(firstRead, secondRead)).IsTrue();
            await Assert.That(firstRead.Revision).IsEqualTo(1);

            var reopened = await new ConnectionCatalogStore(path).ReadAsync(CancellationToken.None).ConfigureAwait(false);
            await Assert.That(reopened.Revision).IsEqualTo(1);
            await Assert.That(reopened.Connections.SequenceEqual([github, otherScope, gitlab,])).IsTrue();
            await Assert.That(reopened.RemovedConnectionIds.Single()).IsEqualTo(removedId);

            var json = JsonNode.Parse(await File.ReadAllTextAsync(path).ConfigureAwait(false))!;
            var persisted = json["connections"]!.AsArray();
            await Assert.That(persisted[0]!["credentialId"]!.GetValue<Guid>()).IsEqualTo(github.CredentialId);
            await Assert.That(persisted[0]!.AsObject().Count).IsEqualTo(7);
            await Assert.That(persisted[0]!["token"]).IsNull();
            await Assert.That(persisted[1]!["profile"]!["nickname"]!.GetValue<string>()).IsEqualTo("Owner");
            await Assert.That(persisted[1]!["profile"]!["avatarBase64"]!.GetValue<string>()).IsEqualTo("AQID");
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
    /// Malformed or unsupported local state is preserved and cannot become an empty catalog.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    [Arguments("{")]
    [Arguments("{}")]
    [Arguments("{\"schemaVersion\":99,\"revision\":0,\"connections\":[],\"removedConnectionIds\":[],\"retiredCredentialIds\":[]}")]
    [Arguments("{\"schemaVersion\":1,\"revision\":0,\"revision\":1,\"connections\":[],"
        + "\"removedConnectionIds\":[],\"retiredCredentialIds\":[]}")]
    public async Task RejectsCorruptAndUnsupportedStateAsync(string content)
    {
        var root = Path.Combine(Path.GetTempPath(), "devagents-catalog-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(root, "connections.json");
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(path, content).ConfigureAwait(false);
            var store = new ConnectionCatalogStore(path);
            await Assert.That(() => store.ReadAsync(CancellationToken.None)).Throws<InvalidDataException>();
            await Assert.That(() => store.ClaimAsync(CancellationToken.None)).Throws<InvalidDataException>();
            await Assert.That(await File.ReadAllTextAsync(path).ConfigureAwait(false)).IsEqualTo(content);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}