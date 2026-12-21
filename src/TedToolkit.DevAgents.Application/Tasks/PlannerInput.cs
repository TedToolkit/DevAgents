using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Tasks;

internal sealed record PlannerInput(RepositoryIdentity Project, IReadOnlyList<ObservedIssue> SelectedIssues,
    IReadOnlyList<RequirementInventory> ExistingInventories, IReadOnlyList<PlannerExistingTask> ExistingTasks,
    IReadOnlyList<TaskBranchContext> Targets, string DefaultTarget, IReadOnlyList<string> UnavailableTargets);