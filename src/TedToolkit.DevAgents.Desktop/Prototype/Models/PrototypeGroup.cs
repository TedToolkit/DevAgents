// -----------------------------------------------------------------------
// <copyright file="PrototypeGroup.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;

using Material.Icons;

using TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed class PrototypeGroup(
    string name, string provider, string server, string namespacePath,
    IReadOnlyList<PrototypeProject> projects, IReadOnlyList<PrototypeGroup> subgroups)
{
    public string Name { get; } = name;

    public string Provider { get; } = provider;

    public string Server { get; } = server;

    public string NamespacePath { get; } = namespacePath;

    public ObservableCollection<PrototypeProject> Projects { get; } = new(projects);

    public IReadOnlyList<PrototypeGroup> Subgroups { get; } = subgroups;

    public ObservableCollection<PrototypeMessage> Conversation { get; } = [];

    /// <summary>
    /// Mixed navigation nodes that support item lookup across sibling collections.
    /// </summary>
    public ObservableCollection<object> Children { get; } = new([.. subgroups, .. projects,]);

    public void AddProject(PrototypeProject project)
    {
        Projects.Add(project);
        Children.Add(project);
    }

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