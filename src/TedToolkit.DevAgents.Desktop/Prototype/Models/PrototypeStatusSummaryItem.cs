using Avalonia.Media;

using CommunityToolkit.Mvvm.Input;

using Material.Icons;

namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

internal sealed record PrototypeStatusSummaryItem(string Status, int Count, MaterialIconKind Icon, IBrush Brush, IRelayCommand Open)
{
    public string Tooltip
    {
        get
        {
            return $"{Count} {Status} · Show tasks with this status";
        }
    }
}