using CommunityToolkit.Mvvm.ComponentModel;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeWorkspaceSettings : ObservableObject
{
    [ObservableProperty]
    public partial int MaxAgents { get; set; } = 4;

    [ObservableProperty]
    public partial string GitLabUrl { get; set; } = "https://gitlab.example.com";
}