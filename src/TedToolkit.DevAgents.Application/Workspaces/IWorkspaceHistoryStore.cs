using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Workspaces;

public interface IWorkspaceHistoryStore
{
    Task<IReadOnlyList<RecentWorkspace>> ReadAsync(CancellationToken cancellationToken);

    Task RememberAsync(string path, CancellationToken cancellationToken);

    Task ForgetAsync(string path, CancellationToken cancellationToken);
}