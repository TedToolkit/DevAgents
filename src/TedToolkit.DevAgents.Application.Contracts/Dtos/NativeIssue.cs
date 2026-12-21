namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record NativeIssue(long Id, int Number, string Title, string? Body, Uri Url, string State, string? StateReason,
    IReadOnlyList<NativeAccount> Assignees, IReadOnlyList<NativeLabel> Labels, NativeMilestone? Milestone, DateTimeOffset UpdatedAt);