using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Repositories;

public interface IRepositoryProvider
{
    RepositoryPlatform Platform { get; }

    Task<RepositorySnapshot> InspectAsync(RepositoryReference repository, CancellationToken cancellationToken);

    Task<IReadOnlyList<RepositoryIssue>> ListIssuesAsync(RepositoryReference repository, CancellationToken cancellationToken);

    Task<RepositoryIssue> CreateIssueAsync(
        RepositoryReference repository, string title, string body, CancellationToken cancellationToken);
}