using System.Collections.ObjectModel;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeGroup(string Name, IReadOnlyList<PrototypeProject> Projects)
{
    public ObservableCollection<PrototypeMessage> Conversation { get; } = [];
}