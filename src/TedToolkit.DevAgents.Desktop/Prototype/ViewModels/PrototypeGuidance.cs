using CommunityToolkit.Mvvm.ComponentModel;

namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed partial class PrototypeGuidance : ObservableObject
{
    [ObservableProperty]
    public partial string Architecture { get; set; } = "";

    [ObservableProperty]
    public partial string Coding { get; set; } = "";

    [ObservableProperty]
    public partial string Verification { get; set; } = "";

    [ObservableProperty]
    public partial string Commits { get; set; } = "Use the repository commit guide. Squash the final reviewed delivery to one commit.";
}