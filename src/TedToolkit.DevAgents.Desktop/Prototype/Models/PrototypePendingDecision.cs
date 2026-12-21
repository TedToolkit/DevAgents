using CommunityToolkit.Mvvm.Input;

namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

internal sealed record PrototypePendingDecision(string Label, string Context, IRelayCommand Open);