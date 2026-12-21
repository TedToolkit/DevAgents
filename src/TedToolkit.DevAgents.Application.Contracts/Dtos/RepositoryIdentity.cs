namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record RepositoryIdentity(RepositoryPlatform Provider, Uri ApiBaseUri, long RepositoryId);