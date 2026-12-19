namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeSettingsViewModel(
    string Title, string Scope, string GuidanceSources, PrototypeProject Project, bool IsProject,
    PrototypeWorkspaceSettings Workspace, PrototypeApplicationSettings Application, bool IsWorkspace = false,
    IReadOnlyList<PrototypeProject>? GroupProjects = null, bool IsApplication = false)
{
    public bool IsGroup
    {
        get
        {
            return GroupProjects is not null;
        }
    }
}