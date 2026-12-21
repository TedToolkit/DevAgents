namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record WorkspaceManifest(int SchemaVersion, Guid WorkspaceId, IReadOnlyList<GitHubConnection> Connections,
    IReadOnlyList<ProjectRegistration> Projects);