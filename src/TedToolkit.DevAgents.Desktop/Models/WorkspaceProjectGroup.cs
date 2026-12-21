namespace TedToolkit.DevAgents.Desktop.Models;

internal sealed record WorkspaceProjectGroup(string Name, IReadOnlyList<WorkspaceProjectEntry> Projects);