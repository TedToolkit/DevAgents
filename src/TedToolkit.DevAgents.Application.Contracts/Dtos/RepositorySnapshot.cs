namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record RepositorySnapshot(string Name, string DefaultBranch, Uri WebUrl);