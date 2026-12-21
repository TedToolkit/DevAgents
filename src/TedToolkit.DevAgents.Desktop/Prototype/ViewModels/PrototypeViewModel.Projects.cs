// -----------------------------------------------------------------------
// <copyright file="PrototypeViewModel.Projects.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;

using TedToolkit.DevAgents.Desktop.Prototype.Models;

namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

internal sealed partial class PrototypeViewModel
{
    public IReadOnlyList<PrototypeGroup> NewProjectGroups
    {
        get
        {
            return Groups.SelectMany(group => group.AllGroups).ToArray();
        }
    }

    [ObservableProperty]
    public partial PrototypeGroup? NewProjectGroup { get; set; }

    [ObservableProperty]
    public partial string NewProjectName { get; set; } = "";

    [ObservableProperty]
    public partial string NewProjectBranch { get; set; } = "development";

    public IReadOnlyList<string> NewProjectVisibilities { get; } = ["Private", "Public",];

    [ObservableProperty]
    public partial string NewProjectVisibility { get; set; } = "Private";

    [ObservableProperty]
    public partial string NewProjectError { get; set; } = "";

    public void BeginNewProject()
    {
        NewProjectGroup = SelectedGroup;
        NewProjectName = "";
        NewProjectBranch = "development";
        NewProjectVisibility = "Private";
        NewProjectError = "";
    }

    public bool TryCreateProject()
    {
        var name = NewProjectName?.Trim() ?? "";
        var branch = NewProjectBranch?.Trim() ?? "";
        var group = NewProjectGroup;
        if (group is null || name.Length == 0 || branch.Length == 0
            || name.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_' or '.')))
        {
            NewProjectError = "Choose a namespace and enter a repository name and target branch.";
            return false;
        }

        if (group.Projects.Any(project => project.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            NewProjectError = "A repository with this name is already registered in the namespace.";
            return false;
        }

        var relativeRemote = $"{group.NamespacePath}/{name}";
        var remote = group.Provider == "GitHub" ? relativeRemote : $"{group.Server}/{relativeRemote}";
        var created = new PrototypeProject(name, remote, group.Provider, branch) { Visibility = NewProjectVisibility, };
        created.Setup.State = "Not started";
        group.AddProject(created);
        SelectedNavigation = created;
        OpenProjectSetup();
        StartProjectSetup();
        Notice = $"Prototype: {created.Visibility} repository {created.Name} created. Complete its setup in chat.";
        return true;
    }
}