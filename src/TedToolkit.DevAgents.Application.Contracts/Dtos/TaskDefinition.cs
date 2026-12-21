namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record TaskDefinition(int Revision, string Kind, string Title, string Objective, string Context,
    IReadOnlyList<string> Scope, IReadOnlyList<string> Constraints, IReadOnlyList<TaskCriterion> AcceptanceCriteria,
    string TargetBranch, string PlanningRevision, IReadOnlyList<TaskSource> Sources,
    IReadOnlyList<TaskPrerequisite> Prerequisites, string Deliverable);