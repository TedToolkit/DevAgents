namespace TedToolkit.DevAgents.Application.Contracts;

public interface IIssueService
{
    Task<(RepositoryIssue Issue, bool Created)> CreateAsync(
        RepositoryReference repository, string workingDirectory, string objective, CancellationToken cancellationToken);
}