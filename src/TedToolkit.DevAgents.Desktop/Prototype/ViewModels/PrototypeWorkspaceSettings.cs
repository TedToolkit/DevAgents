using CommunityToolkit.Mvvm.ComponentModel;

namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed partial class PrototypeWorkspaceSettings : ObservableObject
{
    [ObservableProperty]
    public partial int MaxAgents { get; set; } = 4;

    public IReadOnlyList<string> AgentAllocationModes { get; } =
        ["Use application default", "Per task", "Per TDD slice", "Per role", "Per stage",];

    [ObservableProperty]
    public partial string AgentAllocation { get; set; } = "Use application default";

    [ObservableProperty]
    public partial string GitLabUrl { get; set; } = "https://gitlab.example.com";
}