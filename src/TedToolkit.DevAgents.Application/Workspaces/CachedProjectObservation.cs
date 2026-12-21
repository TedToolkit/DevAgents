using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Workspaces;

public sealed record CachedProjectObservation(RepositoryIdentity Identity, GuidanceObservation? Guidance,
    IssueObservation Issues, string? Diagnostic);