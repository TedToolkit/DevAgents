using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application;
using TedToolkit.DevAgents.Core;

namespace TedToolkit.DevAgents.Infrastructure;

[Singleton<IRepositoryProvider>(Mode = ServiceRegistrationMode.TryAddEnumerable)]
public sealed class GitHubRepositoryProvider(HttpClient client) : IRepositoryProvider
{
    public RepositoryPlatform Platform
    {
        get
        {
            return RepositoryPlatform.GitHub;
        }
    }

    public async Task<RepositorySnapshot> InspectAsync(RepositoryReference repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var segments = RepositoryApi.ParseProjectPath(repository.Project, 2, 2);
        var path = "repos/" + string.Join('/', segments.Select(Uri.EscapeDataString));
        var result = await RepositoryApi.GetAsync(client, repository, path, false, cancellationToken).ConfigureAwait(false);
        return new RepositorySnapshot(
            result.GetProperty("full_name").GetString()!,
            result.GetProperty("default_branch").GetString() ?? "",
            new Uri(result.GetProperty("html_url").GetString()!, UriKind.Absolute));
    }
}