namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record TaskPrerequisite(Guid? TaskId, string? ExternalIssue, string RequiredOutcome, string? TargetBranch = null);