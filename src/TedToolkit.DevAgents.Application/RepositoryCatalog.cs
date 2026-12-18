using TedToolkit.DependencyInjection;

namespace TedToolkit.DevAgents.Application;

[Singleton]
public sealed class RepositoryCatalog(IEnumerable<IRepositoryProvider> providers)
{
    private readonly Dictionary<RepositoryPlatform, IRepositoryProvider> _providers =
        providers.ToDictionary(provider => provider.Platform);

    public static string DefaultApiAddress(in RepositoryPlatform platform)
    {
        return platform switch
        {
            RepositoryPlatform.GitHub => "https://api.github.com/",
            RepositoryPlatform.GitLab => "https://gitlab.com/api/v4/",
            _ => throw new ArgumentOutOfRangeException(nameof(platform)),
        };
    }

    public Task<RepositorySnapshot> InspectAsync(
        in RepositoryPlatform platform,
        string apiAddress,
        string project,
        string credentialVariable,
        in CancellationToken cancellationToken)
    {
        return InspectAsync(
            new RepositoryReference(platform, new Uri(apiAddress, UriKind.Absolute), project, credentialVariable), cancellationToken);
    }

    public Task<RepositorySnapshot> InspectAsync(RepositoryReference repository, in CancellationToken cancellationToken)
    {
        return GetProvider(repository).InspectAsync(repository, cancellationToken);
    }

    public IRepositoryProvider GetProvider(RepositoryReference repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        return _providers[repository.Platform];
    }
}