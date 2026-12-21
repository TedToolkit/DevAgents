using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Contracts.Services;

public interface ITaskService
{
    Task<TaskProjectView> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken);

    Task<TaskPreparation> PrepareAsync(RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection,
        bool queue, CancellationToken cancellationToken);

    Task QueueAsync(RepositoryIdentity project, Guid id, CancellationToken cancellationToken);
}