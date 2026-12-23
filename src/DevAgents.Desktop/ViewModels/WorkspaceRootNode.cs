// -----------------------------------------------------------------------
// <copyright file="WorkspaceRootNode.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceRootNode(RecentWorkspace workspace) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name))]
    [NotifyPropertyChangedFor(nameof(Path))]
    [NotifyPropertyChangedFor(nameof(Available))]
    public partial RecentWorkspace Workspace { get; set; } = workspace;

    public string Name
    {
        get
        {
            return Workspace.Name;
        }
    }

    public string Path
    {
        get
        {
            return Workspace.Path;
        }
    }

    public bool Available
    {
        get
        {
            return Workspace.Available;
        }
    }

    public IReadOnlyList<WorkspaceProjectGroup> Groups { get; set; } = [];

    public DiagnosticState Diagnostics { get; } = new();

    public WorkspaceCatalogPreview? Preview { get; set; }

    public DateTimeOffset? NextSynchronizationAt { get; set; }

    public ObservableCollection<WorkspaceProjectGroup> Children { get; } = [];

    public void ApplySearch(string query)
    {
        var visible = Name.Contains(query, StringComparison.OrdinalIgnoreCase) || Path.Contains(query, StringComparison.OrdinalIgnoreCase)
            ? Groups : WorkspaceNavigationBuilder.FilterGroups(Groups, query, Children);
        WorkspaceNavigationBuilder.Reconcile(Children, visible);
    }

    public bool Contains(object item)
    {
        return item switch
        {
            WorkspaceProjectGroup group => Groups.Concat(Children).SelectMany(child => child.AllGroups).Contains(group),
            WorkspaceProjectEntry project => Groups.SelectMany(child => child.AllProjects).Contains(project),
            _ => false,
        };
    }
}