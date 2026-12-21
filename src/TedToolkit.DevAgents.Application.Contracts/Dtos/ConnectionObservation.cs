namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record ConnectionObservation(GitHubConnection Connection, bool Connected, bool SessionOnly);