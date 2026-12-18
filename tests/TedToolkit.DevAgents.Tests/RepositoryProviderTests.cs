using System.Net;

using TedToolkit.DevAgents.Core;
using TedToolkit.DevAgents.Infrastructure;

namespace TedToolkit.DevAgents.Tests;

internal sealed class RepositoryProviderTests
{
    [Test]
    public async Task GitLabPreservesCustomPortPathAndNestedProjectAsync()
    {
        using var handler = new RecordingHandler("""
            {"path_with_namespace":"group/subgroup/project","default_branch":"development",
             "web_url":"https://gitlab.example.test:8443/team/group/subgroup/project"}
            """);
        using var client = new HttpClient(handler);
        var provider = new GitLabRepositoryProvider(client);
        var repository = new RepositoryReference(
            RepositoryPlatform.GitLab, new Uri("https://gitlab.example.test:8443/team/api/v4/"), "group/subgroup/project", "");

        var result = await provider.InspectAsync(repository, CancellationToken.None).ConfigureAwait(false);

        await Assert.That(handler.RequestUri.AbsoluteUri)
            .IsEqualTo("https://gitlab.example.test:8443/team/api/v4/projects/group%2Fsubgroup%2Fproject");
        await Assert.That(result.DefaultBranch).IsEqualTo("development");
    }

    [Test]
    public async Task GitHubReadsProjectMetadataFromItsApiAsync()
    {
        using var handler = new RecordingHandler("""
            {"full_name":"owner/project","default_branch":"main","html_url":"https://github.com/owner/project"}
            """);
        using var client = new HttpClient(handler);
        var provider = new GitHubRepositoryProvider(client);
        var repository = new RepositoryReference(RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), "owner/project", "");

        var result = await provider.InspectAsync(repository, CancellationToken.None).ConfigureAwait(false);

        await Assert.That(handler.RequestUri.AbsoluteUri).IsEqualTo("https://api.github.com/repos/owner/project");
        await Assert.That(result.Name).IsEqualTo("owner/project");
        await Assert.That(result.DefaultBranch).IsEqualTo("main");
    }

    [Test]
    public async Task OnlyChatGptAuthenticationAllowsSubscriptionTasksAsync()
    {
        await Assert.That(new AgentConnection("chatgpt", "Connected", true).CanUseSubscription).IsTrue();
        await Assert.That(new AgentConnection("apiKey", "Connected", true).CanUseSubscription).IsFalse();
        await Assert.That(new AgentConnection("chatgpt", "Unavailable", false).CanUseSubscription).IsFalse();
    }

    private sealed class RecordingHandler(string body) : HttpMessageHandler
    {
        public Uri RequestUri { get; private set; } = new("https://example.test/");

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri!;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body), });
        }
    }
}