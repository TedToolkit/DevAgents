namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record IssueObservation(IssueSyncState State, IReadOnlyList<ObservedIssue> Issues, IssueChoices Choices,
    DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt, DateTimeOffset? RetryAt, string? Diagnostic);