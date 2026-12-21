namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record GuidanceObservation(string Branch, string? Revision, bool RevisionAvailable, IReadOnlyList<GuidanceFile> Files);