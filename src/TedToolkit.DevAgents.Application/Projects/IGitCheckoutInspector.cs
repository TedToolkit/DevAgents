using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Projects;

public interface IGitCheckoutInspector
{
    Task<IReadOnlyList<GitCheckout>> DiscoverAsync(string root, CancellationToken cancellationToken);

    Task<GitCheckout> InspectAsync(string root, string checkout, CancellationToken cancellationToken);

    Task<GitCheckout> ConfigureRemoteAsync(string root, string checkout, RepositoryPlatform provider, string address,
        CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<string, string>> ReadGuidanceAsync(string checkout, string branch, string revision,
        CancellationToken cancellationToken);

    Task<GuidanceObservation> InspectGuidanceAsync(string checkout, string branch, string revision, CancellationToken cancellationToken);
}