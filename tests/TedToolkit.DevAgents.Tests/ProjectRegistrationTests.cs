using TedToolkit.DevAgents.Infrastructure.Workspaces;

namespace TedToolkit.DevAgents.Tests;

internal sealed class ProjectRegistrationTests
{
    [Test]
    [Arguments("https://github.com/TedToolkit/DevAgents.git", "TedToolkit/DevAgents")]
    [Arguments("git@github.com:TedToolkit/DevAgents.git", "TedToolkit/DevAgents")]
    [Arguments("ssh://git@github.com/TedToolkit/DevAgents", "TedToolkit/DevAgents")]
    [Arguments("https://secret@github.com/TedToolkit/DevAgents", null)]
    [Arguments("https://github.com.example/TedToolkit/DevAgents", null)]
    public async Task AcceptsOnlySupportedGitHubRemoteAsync(string remote, string? expected)
    {
        await Assert.That(GitCheckoutInspector.GitHubFullName(remote)).IsEqualTo(expected);
    }
}