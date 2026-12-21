using System.Text.Json.Serialization;

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record TaskCriterion(string Id, string Outcome, string Proof,
    [property: JsonRequired] TaskCriterionKind Kind = TaskCriterionKind.Outcome);