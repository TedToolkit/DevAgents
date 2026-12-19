using CommunityToolkit.Mvvm.ComponentModel;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeRoleRuntime(string role) : ObservableObject
{
    public string Role { get; } = role;

    public IReadOnlyList<string> Options { get; } = ["Use project default", "Codex", "Claude Code", "Antigravity",];

    [ObservableProperty]
    public partial string Runtime { get; set; } = "Use project default";
}