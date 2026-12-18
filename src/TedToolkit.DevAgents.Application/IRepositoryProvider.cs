using TedToolkit.DevAgents.Core;

namespace TedToolkit.DevAgents.Application;

public interface IRepositoryProvider
{
    RepositoryPlatform Platform { get; }

    Task<RepositorySnapshot> InspectAsync(RepositoryReference repository, CancellationToken cancellationToken);
}