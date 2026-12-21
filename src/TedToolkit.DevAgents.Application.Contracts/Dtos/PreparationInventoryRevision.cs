namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record PreparationInventoryRevision(long IssueId, string SourceRevision, string InventoryDigest);