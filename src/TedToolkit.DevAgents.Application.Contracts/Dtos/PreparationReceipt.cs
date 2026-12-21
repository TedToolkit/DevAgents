namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record PreparationReceipt(int SchemaVersion, Guid Id, Guid RequestId, Guid WorkspaceId, RepositoryIdentity Project,
    DateTimeOffset VerifiedAt, IReadOnlyList<TaskIssueSelection> Sources, IReadOnlyList<PreparationTarget> Targets,
    string? ProposalDigest, string? AttemptDigest, IReadOnlyList<PreparationTaskRevision> TaskRevisions,
    IReadOnlyList<PreparationInventoryRevision> Inventories, IReadOnlyList<PreparationCheck> Checks);