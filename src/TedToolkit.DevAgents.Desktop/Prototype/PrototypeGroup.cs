using System.Collections.ObjectModel;

using Material.Icons;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeGroup(
    string Name, string Provider, string Server, string NamespacePath,
    IReadOnlyList<PrototypeProject> Projects, IReadOnlyList<PrototypeGroup> Subgroups)
{
    public ObservableCollection<PrototypeMessage> Conversation { get; } = [];

    public PrototypeGuidance Guidance { get; } = new();

    /// <summary>
    /// Mixed navigation nodes that support item lookup across sibling collections.
    /// </summary>
    public object[] Children { get; } = [.. Subgroups, .. Projects,];

    public IEnumerable<PrototypeProject> AllProjects
    {
        get
        {
            return Projects.Concat(Subgroups.SelectMany(group => group.AllProjects));
        }
    }

    public IEnumerable<PrototypeGroup> AllGroups
    {
        get
        {
            return Subgroups.SelectMany(group => group.AllGroups).Prepend(this);
        }
    }

    public MaterialIconKind Icon
    {
        get
        {
            if (NamespacePath.Contains('/', StringComparison.Ordinal))
            {
                return MaterialIconKind.FolderOutline;
            }

            return Provider == "GitHub" ? MaterialIconKind.Github : MaterialIconKind.Gitlab;
        }
    }

    public string Tooltip
    {
        get
        {
            return $"{Provider} · {Server}/{NamespacePath}";
        }
    }
}