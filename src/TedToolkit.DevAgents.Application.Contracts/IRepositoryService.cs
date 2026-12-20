namespace TedToolkit.DevAgents.Application.Contracts;

public interface IRepositoryService
{
    string DefaultApiAddress(RepositoryPlatform platform);

    Task<RepositorySnapshot> InspectAsync(
        RepositoryPlatform platform, string apiAddress, string project, string credentialVariable, CancellationToken cancellationToken);
}