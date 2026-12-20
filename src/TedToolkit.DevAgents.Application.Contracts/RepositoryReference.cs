namespace TedToolkit.DevAgents.Application.Contracts;

public sealed record RepositoryReference(
    RepositoryPlatform Platform,
    Uri ApiBaseUri,
    string Project,
    string CredentialVariable);