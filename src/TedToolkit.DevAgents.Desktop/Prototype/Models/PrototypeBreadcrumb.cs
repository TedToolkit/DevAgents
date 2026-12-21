using CommunityToolkit.Mvvm.Input;

namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

internal sealed record PrototypeBreadcrumb(string Label, IRelayCommand? Navigate)
{
    public bool IsLink
    {
        get
        {
            return Navigate is not null;
        }
    }
}