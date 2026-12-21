namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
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