using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Contracts.Services;

public interface IIssueService
{
    Task<(RepositoryIssue Issue, bool Created)> CreateAsync(
        RepositoryReference repository, string workingDirectory, string objective, CancellationToken cancellationToken);
}