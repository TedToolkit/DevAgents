using CommunityToolkit.Mvvm.Input;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeStatusSummaryItem(string Label, string Status, IRelayCommand Open);