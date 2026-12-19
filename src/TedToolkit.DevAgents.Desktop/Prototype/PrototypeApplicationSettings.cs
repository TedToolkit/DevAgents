using CommunityToolkit.Mvvm.ComponentModel;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeApplicationSettings : ObservableObject
{
    [ObservableProperty]
    public partial int MaxAgents { get; set; } = 4;

    public IReadOnlyList<string> Runtimes { get; } = ["Codex", "Claude Code", "Antigravity",];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DefaultUsage))]
    public partial string DefaultRuntime { get; set; } = "Codex";

    public IReadOnlyList<PrototypeRuntimeUsage> Usage { get; } =
        [new("Codex", "24%", "42%", "Sample · next reset in 2h 10m"),
            new("Claude Code", "41%", "63%", "Sample · next reset in 1h 20m"),
            new("Antigravity", "18%", "35%", "Sample · next reset in 3h 40m"),];

    public PrototypeRuntimeUsage DefaultUsage
    {
        get
        {
            return Usage.First(item => item.Runtime == DefaultRuntime);
        }
    }
}