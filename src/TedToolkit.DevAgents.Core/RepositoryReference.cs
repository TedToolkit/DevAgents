namespace TedToolkit.DevAgents.Core;

public sealed record RepositoryReference(
    RepositoryPlatform Platform,
    Uri ApiBaseUri,
    string Project,
    string CredentialVariable);