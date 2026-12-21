namespace TedToolkit.DevAgents.Application.Workspaces;

public interface IWorkspaceCacheStore
{
    Task<WorkspaceObservationCache?> ReadAsync(Guid workspaceId, CancellationToken cancellationToken);

    Task WriteAsync(WorkspaceObservationCache cache, CancellationToken cancellationToken);
}