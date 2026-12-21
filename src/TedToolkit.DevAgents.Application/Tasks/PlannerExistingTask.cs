using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Tasks;

internal sealed record PlannerExistingTask(Guid TaskId, int DefinitionRevision, string Kind, string Title, string Objective,
    string TargetBranch, IReadOnlyList<string> Scope, IReadOnlyList<string> Constraints, IReadOnlyList<TaskCriterion> AcceptanceCriteria,
    string Deliverable, string PlanningRevision, IReadOnlyList<TaskPrerequisite> Prerequisites,
    IReadOnlyList<PlannerExistingTask.Source> Sources)
{
    internal sealed record Source(long IssueId, string Revision, IReadOnlyList<TaskCoverage> Coverage);

    public static PlannerExistingTask From(PreparedTask task)
    {
        var definition = task.Current;
        return new(task.Id, definition.Revision, definition.Kind, definition.Title, definition.Objective, definition.TargetBranch,
            definition.Scope, definition.Constraints, definition.AcceptanceCriteria, definition.Deliverable, definition.PlanningRevision,
            definition.Prerequisites,
            definition.Sources.Select(source => new Source(source.Snapshot.Issue.Id, source.Snapshot.Revision, source.Coverage)).ToArray());
    }
}