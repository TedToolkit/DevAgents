using System.Windows.Input;

using Material.Icons;

namespace TedToolkit.DevAgents.Desktop.Models;

internal sealed record WorkspaceScopeChild(string Name, string Detail, MaterialIconKind Icon, string Tooltip, ICommand Open);