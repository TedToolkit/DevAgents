namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeSettingsViewModel(
    string Title, string Scope, string GuidanceSources, PrototypeProject Project, bool IsProject,
    PrototypeWorkspaceSettings Workspace, bool IsWorkspace = false, IReadOnlyList<PrototypeProject>? GroupProjects = null)
{
    public bool IsGroup
    {
        get
        {
            return GroupProjects is not null;
        }
    }
}