using CommunityToolkit.Mvvm.Input;

using Material.Icons;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeScopeChild(string Name, string Detail, MaterialIconKind Icon, IRelayCommand Open);