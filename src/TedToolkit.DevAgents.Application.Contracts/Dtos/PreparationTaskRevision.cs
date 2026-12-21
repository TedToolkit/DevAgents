namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record PreparationTaskRevision(Guid TaskId, int DefinitionRevision, string DefinitionDigest);