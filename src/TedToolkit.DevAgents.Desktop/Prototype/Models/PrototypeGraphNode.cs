using Avalonia.Media;

using CommunityToolkit.Mvvm.Input;

using Material.Icons;

namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

internal sealed record PrototypeGraphNode(
    string Reference, string Title, string State, MaterialIconKind Icon, IBrush Brush, double X, double Y, IRelayCommand? Open);