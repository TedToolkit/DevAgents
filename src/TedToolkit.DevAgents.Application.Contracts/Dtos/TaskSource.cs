namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record TaskSource(TaskIssueSelection Source, IReadOnlyList<TaskCoverage> Coverage);