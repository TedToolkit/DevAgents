namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record TaskSource(ObservedIssue Snapshot, IReadOnlyList<TaskCoverage> Coverage);