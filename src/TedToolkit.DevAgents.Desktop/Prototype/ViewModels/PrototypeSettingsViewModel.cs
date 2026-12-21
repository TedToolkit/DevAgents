namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

internal sealed record PrototypeSettingsViewModel(
    string Title, string Scope, string GuidanceSources, PrototypeWorkspaceSettings Workspace,
    PrototypeApplicationSettings Application, bool IsWorkspace = false,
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