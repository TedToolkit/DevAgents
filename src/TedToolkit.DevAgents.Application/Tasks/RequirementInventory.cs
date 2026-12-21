using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Tasks;

public sealed record RequirementInventory(ObservedIssue Source, IReadOnlyList<SourceRequirement> Requirements);