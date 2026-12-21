using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Tasks;

internal sealed record TaskWorkspaceContext(Guid WorkspaceId, string Root, ProjectRegistration Registration, string ManifestRevision,
    object Slot, string CredentialFingerprint, string WorkingDirectory, IReadOnlyList<ObservedIssue> Sources, TaskBranchContext Target);