namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record RepositoryReference(
    RepositoryPlatform Platform,
    Uri ApiBaseUri,
    string Project,
    string CredentialVariable);