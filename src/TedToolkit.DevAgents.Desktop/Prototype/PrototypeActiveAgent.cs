using CommunityToolkit.Mvvm.Input;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeActiveAgent(string WorkspaceName, PrototypeTask Task, IRelayCommand Open);