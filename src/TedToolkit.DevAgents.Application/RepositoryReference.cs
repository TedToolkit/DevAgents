namespace TedToolkit.DevAgents.Application;

public sealed record RepositoryReference(
    RepositoryPlatform Platform,
    Uri ApiBaseUri,
    string Project,
    string CredentialVariable);