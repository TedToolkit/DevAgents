using System.Text.Json.Serialization;

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record SourceRequirement(string Id, string Text, string? TargetBranch = null,
    [property: JsonRequired] TaskCriterionKind Kind = TaskCriterionKind.Outcome);