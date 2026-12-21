namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record IssueIntakeRule(AssigneeMode AssigneeMode, long? AssigneeId, IReadOnlyList<long> RequiredLabelIds,
    long? MilestoneId)
{
    public static IssueIntakeRule Default { get; } = new(AssigneeMode.ConnectedAccount, null, [], null);
}