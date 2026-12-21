// -----------------------------------------------------------------------
// <copyright file="B04CompatibilityTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Security.Cryptography;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Tasks;
using TedToolkit.DevAgents.Infrastructure.Tasks;

namespace TedToolkit.DevAgents.Tests.TaskProjectStoreTests;

internal sealed class B04CompatibilityTests
{
    /// <summary>
    /// Reopens the exact fake-only v2 state written by PrepareAsyncTests.ReusesPreparedTaskAfterReopenAsync
    /// at B04 commit 6332184cced9474e1154954c751c5b932e97dd51, retaining its original receipt hashes.
    /// </summary>
    [Test]
    public async Task ReopensFrozenB04ReceiptsAsync()
    {
        var resource = typeof(B04CompatibilityTests).Assembly.GetManifestResourceStream("b04-v2-state.json")
            ?? throw new InvalidDataException("The frozen B04 Task state fixture is missing.");
        await using var resourceLifetime = resource.ConfigureAwait(false);
        var buffer = new MemoryStream();
        await using var bufferLifetime = buffer.ConfigureAwait(false);
        await resource.CopyToAsync(buffer, CancellationToken.None).ConfigureAwait(false);
        var bytes = buffer.ToArray();
        const string fixtureDigest = "DF0D8EE266A2240C5CAD43CDC8CB8BF0AC57F5D520B8695877D83BD31653792F";
        await Assert.That(Convert.ToHexString(SHA256.HashData(bytes))).IsEqualTo(fixtureDigest);

        var root = Path.Combine(Path.GetTempPath(), "devagents-b04-" + Guid.NewGuid().ToString("N"));
        var workspace = Guid.Parse("a1b0189b-cd0b-4c83-8482-6506bbae40a7");
        var project = new RepositoryIdentity(RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), 42);
        Directory.CreateDirectory(root);
        try
        {
            var store = new TaskProjectStore(root);
            var claim = await store.ClaimAsync(workspace, project, CancellationToken.None).ConfigureAwait(false);
            await using (claim.ConfigureAwait(false))
            {
                await claim.WriteAsync(claim.Data, CancellationToken.None).ConfigureAwait(false);
            }

            var path = Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories).Single();
            await File.WriteAllBytesAsync(path, bytes, CancellationToken.None).ConfigureAwait(false);
            var restored = await new TaskProjectStore(root).ReadAsync(workspace, project, CancellationToken.None).ConfigureAwait(false);
            var task = restored.Tasks.Single();
            var preparation = restored.Preparations.Single();
            const string definitionDigest = "FE96BC9DA2C451CA6C06107E3301A1A8D8ED567D906DCFB7E420ED5968F47C3E";
            const string attemptDigest = "A5C097EB071BADC7F0D3A9901C2F5E7603EF701F0C37382BEA98ACEB98E4DB84";
            await Assert.That(task.Id).IsEqualTo(1);
            await Assert.That(task.LegacyId).IsEqualTo(Guid.Parse("4801da83-f0df-49a2-9233-9bf4243441f7"));
            await Assert.That(restored.SchemaVersion).IsEqualTo(3);
            await Assert.That(restored.TaskHighWater).IsEqualTo(1);
            await Assert.That(restored.RevisionReceipts).IsNull();
            await Assert.That(restored.Inventories.Count).IsEqualTo(1);
            await Assert.That(preparation.Clarifications).IsNull();
            await Assert.That(preparation.Attempts.Single().Clarifications).IsNull();
            await Assert.That(preparation.Receipts!.Count).IsEqualTo(2);
            await Assert.That(preparation.Receipts![0].AttemptDigest).IsEqualTo(attemptDigest);
            await Assert.That(VerifiedTaskAdmission.AttemptDigest(preparation.Attempts.Single())).IsEqualTo(attemptDigest);
            await Assert.That(VerifiedTaskAdmission.DefinitionDigest(task.Current)).IsEqualTo(definitionDigest);
            await Assert.That(preparation.Receipts!.All(item => item.TaskRevisions.Single().DefinitionDigest == definitionDigest)).IsTrue();
            var retained = await File.ReadAllBytesAsync(path + ".v2", CancellationToken.None).ConfigureAwait(false);
            await Assert.That(Convert.ToHexString(SHA256.HashData(retained))).IsEqualTo(fixtureDigest);
            var reopened = await store.ReadAsync(workspace, project, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(reopened.Tasks.Single().Id).IsEqualTo(1);
            await Assert.That(reopened.TaskHighWater).IsEqualTo(1);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}