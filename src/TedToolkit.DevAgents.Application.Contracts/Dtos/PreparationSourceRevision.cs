namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record PreparationSourceRevision(TaskIssueSelection Source, string SnapshotDigest, string? InventoryDigest);