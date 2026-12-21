namespace TedToolkit.DevAgents.Application.Workspaces;

public sealed record WorkspaceObservationCache(int SchemaVersion, Guid WorkspaceId,
    IReadOnlyList<CachedProjectObservation> Projects);