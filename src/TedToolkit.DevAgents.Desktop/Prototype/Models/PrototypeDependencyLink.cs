using CommunityToolkit.Mvvm.Input;

namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

internal sealed record PrototypeDependencyLink(string Reference, IRelayCommand Open);