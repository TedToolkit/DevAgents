namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record ProjectRegistration(RepositoryIdentity Identity, Guid ConnectionId, long LastKnownOwnerId,
    string LastKnownFullName, string LastKnownDefaultBranch, string CheckoutPath, string RemoteName, string? TargetBranchOverride,
    IssueIntakeRule Intake, int IssueSyncIntervalSeconds);