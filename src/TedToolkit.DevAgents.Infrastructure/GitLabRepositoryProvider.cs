using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application;
using TedToolkit.DevAgents.Core;

namespace TedToolkit.DevAgents.Infrastructure;

[Singleton<IRepositoryProvider>(Mode = ServiceRegistrationMode.TryAddEnumerable)]
public sealed class GitLabRepositoryProvider(HttpClient client) : IRepositoryProvider
{
    public RepositoryPlatform Platform
    {
        get
        {
            return RepositoryPlatform.GitLab;
        }
    }

    public async Task<RepositorySnapshot> InspectAsync(RepositoryReference repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var segments = RepositoryApi.ParseProjectPath(repository.Project, 2);
        var path = "projects/" + Uri.EscapeDataString(string.Join('/', segments));
        var result = await RepositoryApi.GetAsync(client, repository, path, true, cancellationToken).ConfigureAwait(false);
        return new RepositorySnapshot(
            result.GetProperty("path_with_namespace").GetString()!,
            result.GetProperty("default_branch").GetString() ?? "",
            new Uri(result.GetProperty("web_url").GetString()!, UriKind.Absolute));
    }
}