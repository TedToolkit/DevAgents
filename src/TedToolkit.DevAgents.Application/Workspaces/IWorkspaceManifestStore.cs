using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Workspaces;

public interface IWorkspaceManifestStore
{
    Task<IAsyncDisposable> ClaimAsync(string root, CancellationToken cancellationToken);

    Task<WorkspaceDocument?> ReadAsync(string root, CancellationToken cancellationToken);

    Task<WorkspaceDocument> WriteAsync(string root, WorkspaceManifest manifest, string? expectedRevision,
        CancellationToken cancellationToken);
}