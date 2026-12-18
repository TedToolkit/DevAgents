using CommunityToolkit.Mvvm.ComponentModel;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeWorkspaceSettings : ObservableObject
{
    [ObservableProperty]
    public partial int MaxAgents { get; set; } = 4;

    public IReadOnlyList<string> AgentAllocationModes { get; } = ["Per task", "Per TDD slice", "Per role", "Per stage",];

    [ObservableProperty]
    public partial string AgentAllocation { get; set; } = "Per TDD slice";

    [ObservableProperty]
    public partial string GitLabUrl { get; set; } = "https://gitlab.example.com";
}