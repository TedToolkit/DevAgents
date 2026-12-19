using System.Collections.ObjectModel;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeWorkspace(string Name, string Folder, IReadOnlyList<PrototypeGroup> Groups)
{
    public PrototypeWorkspaceSettings Settings { get; } = new();

    public ObservableCollection<PrototypeMessage> Conversation { get; } = [];
}