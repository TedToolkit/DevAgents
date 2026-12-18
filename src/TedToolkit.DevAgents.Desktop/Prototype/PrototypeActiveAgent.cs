using CommunityToolkit.Mvvm.Input;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeActiveAgent(PrototypeTask Task, IRelayCommand Open);