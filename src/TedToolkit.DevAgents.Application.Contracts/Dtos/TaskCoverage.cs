namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record TaskCoverage(string RequirementId, IReadOnlyList<string> CriterionIds);