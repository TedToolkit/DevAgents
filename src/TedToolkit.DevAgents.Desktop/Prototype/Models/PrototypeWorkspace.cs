using System.Collections.ObjectModel;

using TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

internal sealed record PrototypeWorkspace(string Name, string Folder, IReadOnlyList<PrototypeGroup> Groups)
{
    public PrototypeWorkspaceSettings Settings { get; } = new();

    public ObservableCollection<PrototypeMessage> Conversation { get; } = [];
}