using CommunityToolkit.Mvvm.Input;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeDependencyLink(string Reference, IRelayCommand Open);