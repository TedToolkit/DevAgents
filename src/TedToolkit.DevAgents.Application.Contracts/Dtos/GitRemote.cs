namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record GitRemote(string Name, string FullName, RepositoryPlatform? Platform = RepositoryPlatform.GitHub,
    string? Address = null);