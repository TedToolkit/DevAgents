using Microsoft.Extensions.DependencyInjection;

using TedToolkit.DevAgents.Application;
using TedToolkit.DevAgents.Infrastructure.Agents;

namespace TedToolkit.DevAgents.Tests;

internal sealed class DependencyRegistrationTests
{
    [Test]
    public async Task GeneratedModulesResolveBothRepositoryProvidersAsync()
    {
        var services = new ServiceCollection();
        services.AddSingleton(new CodexRuntimeOptions("codex"));
        services.AddTedToolkitDevAgentsInfrastructureModule();
        var provider = services.BuildServiceProvider(new ServiceProviderOptions() { ValidateOnBuild = true, });
        await using var providerLifetime = provider.ConfigureAwait(false);
        var platforms = provider.GetServices<IRepositoryProvider>().Select(repository => repository.Platform).ToArray();

        await Assert.That(platforms).Contains(RepositoryPlatform.GitHub);
        await Assert.That(platforms).Contains(RepositoryPlatform.GitLab);
        await Assert.That(platforms.Length).IsEqualTo(2);
        await Assert.That(provider.GetRequiredService<AgentWorkflow>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<RepositoryCatalog>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IssueWorkflow>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<ICodexRuntime>()).IsNotNull();
    }
}