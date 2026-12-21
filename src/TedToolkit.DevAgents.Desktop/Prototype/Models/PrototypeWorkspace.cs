using System.Collections.ObjectModel;

using TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed record PrototypeWorkspace(string Name, string Folder, IReadOnlyList<PrototypeGroup> Groups)
{
    public PrototypeWorkspaceSettings Settings { get; } = new();

    public ObservableCollection<PrototypeMessage> Conversation { get; } = [];
}