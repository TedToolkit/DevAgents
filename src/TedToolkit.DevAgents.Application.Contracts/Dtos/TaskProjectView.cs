namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record TaskProjectView(IReadOnlyList<TaskOverview> Tasks, IReadOnlyList<TaskPreparation> Preparations,
    IReadOnlyList<ObservedIssue> IssueSnapshots, IReadOnlyList<RequirementInventory> Inventories);