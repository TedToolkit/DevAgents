using CommunityToolkit.Mvvm.ComponentModel;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeGuidance : ObservableObject
{
    [ObservableProperty]
    public partial string Architecture { get; set; } = "";

    [ObservableProperty]
    public partial string Coding { get; set; } = "";

    [ObservableProperty]
    public partial string Verification { get; set; } = "";
}