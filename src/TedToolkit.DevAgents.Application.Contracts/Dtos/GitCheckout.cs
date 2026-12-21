namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record GitCheckout(string RelativePath, IReadOnlyList<GitRemote> Remotes, string? Diagnostic = null);