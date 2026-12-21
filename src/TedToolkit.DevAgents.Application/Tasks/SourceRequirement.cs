using System.Text.Json.Serialization;

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Tasks;

public sealed record SourceRequirement(string Id, string Text, string? TargetBranch = null,
    [property: JsonRequired] TaskCriterionKind Kind = TaskCriterionKind.Outcome);