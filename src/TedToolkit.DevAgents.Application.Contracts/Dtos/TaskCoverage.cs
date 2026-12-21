namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record TaskCoverage(string RequirementId, string Requirement, IReadOnlyList<string> CriterionIds);