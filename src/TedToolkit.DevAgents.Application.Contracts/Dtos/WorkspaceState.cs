namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record WorkspaceState(string? Root, WorkspaceManifest? Manifest, IReadOnlyList<ConnectionObservation> Connections,
    IReadOnlyList<ProjectObservation> Projects, IReadOnlyList<GitCheckout> DiscoveredCheckouts);