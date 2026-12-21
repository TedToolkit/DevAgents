namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record TaskOverview(PreparedTask Task, PreparedTaskStatus Status, string? Blocker, bool CanQueue = false);