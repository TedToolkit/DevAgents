namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record GitHubConnection(Guid Id, RepositoryPlatform Provider, Uri ApiBaseUri, long AccountId,
    string LastKnownLogin);