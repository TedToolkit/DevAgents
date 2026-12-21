using System.Windows.Input;

namespace TedToolkit.DevAgents.Desktop.Models;

internal sealed record WorkspaceBreadcrumb(string Label, ICommand? Navigate)
{
    public bool IsLink
    {
        get
        {
            return Navigate is not null;
        }
    }
}