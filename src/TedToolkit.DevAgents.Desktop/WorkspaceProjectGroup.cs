using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Desktop;

internal sealed record WorkspaceProjectGroup(string Name, IReadOnlyList<ProjectObservation> Projects);