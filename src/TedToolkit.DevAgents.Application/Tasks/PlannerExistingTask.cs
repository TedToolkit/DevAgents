using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Tasks;

internal sealed record PlannerExistingTask(Guid TaskId, TaskDefinition Definition);