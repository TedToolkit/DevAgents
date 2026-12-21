namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record RequirementInventory(TaskIssueSelection Source, IReadOnlyList<SourceRequirement> Requirements);