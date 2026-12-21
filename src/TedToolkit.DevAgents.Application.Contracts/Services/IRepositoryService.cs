using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Contracts.Services;

public interface IRepositoryService
{
    string DefaultApiAddress(RepositoryPlatform platform);

    Task<RepositorySnapshot> InspectAsync(
        RepositoryPlatform platform, string apiAddress, string project, string credentialVariable, CancellationToken cancellationToken);
}