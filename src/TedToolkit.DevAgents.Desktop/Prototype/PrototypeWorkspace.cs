using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.Input;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeWorkspace(string Name, string Folder, IReadOnlyList<PrototypeGroup> Groups)
{
    public PrototypeWorkspaceSettings Settings { get; } = new();

    public ObservableCollection<PrototypeMessage> Conversation { get; } = [];

    public IRelayCommand? Switch { get; set; }
}