namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record IssueChoices(IReadOnlyList<NativeAccount> Assignees, IReadOnlyList<NativeLabel> Labels,
    IReadOnlyList<NativeMilestone> Milestones);