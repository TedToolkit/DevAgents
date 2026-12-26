// -----------------------------------------------------------------------
// <copyright file="GitHubConnectionTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Tests;

internal sealed class GitHubConnectionTests
{
    [Test]
    public async Task DesktopSignInCompletesWhileIssueSynchronizationContinuesAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var connection = fixture.Service.State.Connections[0].Connection;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.IssueGate = gate;
        try
        {
            await fixture.Service.SignInWithGitHubAsync(new Progress<GitHubDeviceSignInChallenge>(), true, connection.Id, null,
                CancellationToken.None, deferSynchronization: true).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await Assert.That(fixture.Service.State.Connections[0].Connected).IsTrue();
        }
        finally
        {
            gate.TrySetResult();
            await fixture.Service.RefreshDueAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    [Test]
    public async Task ConnectionReferenceIsSecretFreeAndReconnectRequiresSameAccountAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var connection = fixture.Service.State.Connections[0].Connection;
        await Assert.That(connection.AccountId).IsEqualTo(7);
        await Assert.That(fixture.Service.State.Connections[0].SessionOnly).IsTrue();
        var catalog = await File.ReadAllTextAsync(fixture.CatalogPath).ConfigureAwait(false);
        var project = await File.ReadAllTextAsync(Path.Combine(fixture.Checkout, ".devagents", "project.json")).ConfigureAwait(false);
        await Assert.That(catalog.Contains("test-token", StringComparison.Ordinal)).IsFalse();
        await Assert.That(project.Contains("test-token", StringComparison.Ordinal)).IsFalse();
        fixture.AccountId = 8;
        await Assert.That(() => fixture.Service.ConnectAsync("new-token", true, connection.Id, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(fixture.Service.State.Connections[0].Connection.Id).IsEqualTo(connection.Id);
    }
}