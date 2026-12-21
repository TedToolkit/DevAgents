using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Tasks;

public interface ITaskProjectStore
{
    Task<TaskProjectData> ReadAsync(Guid workspaceId, RepositoryIdentity project, CancellationToken cancellationToken);

    Task<ITaskProjectClaim> ClaimAsync(Guid workspaceId, RepositoryIdentity project, CancellationToken cancellationToken);
}