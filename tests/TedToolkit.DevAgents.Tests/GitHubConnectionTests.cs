namespace TedToolkit.DevAgents.Tests;

internal sealed class GitHubConnectionTests
{
    [Test]
    public async Task ConnectionReferenceIsSecretFreeAndReconnectRequiresSameAccountAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var connection = fixture.Service.State.Connections[0].Connection;
        await Assert.That(connection.AccountId).IsEqualTo(7);
        await Assert.That(fixture.Service.State.Connections[0].SessionOnly).IsTrue();
        var manifest = await File.ReadAllTextAsync(Path.Combine(fixture.Root, "devagents.workspace.json")).ConfigureAwait(false);
        await Assert.That(manifest.Contains("test-token", StringComparison.Ordinal)).IsFalse();
        fixture.AccountId = 8;
        await Assert.That(() => fixture.Service.ConnectAsync("new-token", true, connection.Id, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(fixture.Service.State.Connections[0].Connection.Id).IsEqualTo(connection.Id);
    }
}