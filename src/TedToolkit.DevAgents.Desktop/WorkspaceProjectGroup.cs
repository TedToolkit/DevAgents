namespace TedToolkit.DevAgents.Desktop;

internal sealed record WorkspaceProjectGroup(string Name, IReadOnlyList<WorkspaceProjectEntry> Projects);