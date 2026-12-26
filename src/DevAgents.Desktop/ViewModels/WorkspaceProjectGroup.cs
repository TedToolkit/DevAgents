// -----------------------------------------------------------------------
// <copyright file="WorkspaceProjectGroup.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;

using Avalonia.Media.Imaging;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed class WorkspaceProjectGroup(string key, string name, RepositoryPlatform? provider, string server,
    string namespacePath, bool isLocal, IReadOnlyList<WorkspaceProjectGroup> subgroups,
    IReadOnlyList<WorkspaceProjectEntry> projects) : ObservableObject
{
    public string Key { get; } = key;

    public string Name { get; private set; } = name;

    public RepositoryPlatform? Provider { get; } = provider;

    public string Server { get; } = server;

    public string NamespacePath { get; } = namespacePath;

    public bool IsLocal { get; } = isLocal;

    public IReadOnlyList<WorkspaceProjectGroup> Subgroups { get; private set; } = subgroups;

    public IReadOnlyList<WorkspaceProjectEntry> Projects { get; private set; } = projects;

    public DiagnosticState Diagnostics { get; } = new();

    /// <summary>
    /// Mixed navigation nodes that support item lookup across sibling collections.
    /// </summary>
    public ObservableCollection<object> Children { get; } = [.. subgroups, .. projects,];

    private string? _avatarData;

    private int _projectCount = projects.Count + subgroups.Sum(group => group.ProjectCount);

    public Bitmap? Avatar
    {
        get
        {
            return ProjectAvatarImages.GetBase64(_avatarData);
        }
    }

    internal bool RefreshPresentation()
    {
        var avatar = AllProjects.Select(entry => entry.Project?.Presentation?.GroupAvatars?.GetValueOrDefault(NamespacePath))
            .FirstOrDefault(value => value is not null);
        if (_avatarData == avatar)
        {
            return false;
        }

        _avatarData = avatar;
        OnPropertyChanged(nameof(Avatar));
        return true;
    }

    internal void UpdateName(string value)
    {
        if (Name == value)
        {
            return;
        }

        Name = value;
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(DisplayPath));
        OnPropertyChanged(nameof(Tooltip));
        OnPropertyChanged(nameof(ProviderLabel));
    }

    internal void UpdateChildren(IReadOnlyList<WorkspaceProjectGroup> nextGroups, IReadOnlyList<WorkspaceProjectEntry> nextProjects)
    {
        if (!Subgroups.SequenceEqual(nextGroups) || !Projects.SequenceEqual(nextProjects))
        {
            Subgroups = nextGroups;
            Projects = nextProjects;
            WorkspaceNavigationBuilder.Reconcile(Children, [.. nextGroups, .. nextProjects,]);
        }

        var count = Projects.Count + Subgroups.Sum(group => group.ProjectCount);
        if (_projectCount != count)
        {
            _projectCount = count;
            OnPropertyChanged(nameof(ProjectCount));
        }

        RefreshPresentation();
    }

    public IEnumerable<WorkspaceProjectEntry> AllProjects
    {
        get
        {
            return Projects.Concat(Subgroups.SelectMany(group => group.AllProjects));
        }
    }

    public IEnumerable<WorkspaceProjectGroup> AllGroups
    {
        get
        {
            return Subgroups.SelectMany(group => group.AllGroups).Prepend(this);
        }
    }

    public int ProjectCount
    {
        get
        {
            return _projectCount;
        }
    }

    public MaterialIconKind Icon
    {
        get
        {
            if (IsLocal)
            {
                return MaterialIconKind.SourceRepository;
            }

            return Provider switch
            {
                RepositoryPlatform.GitHub => MaterialIconKind.Github,
                RepositoryPlatform.GitLab => MaterialIconKind.Gitlab,
                _ => MaterialIconKind.SourceRepository,
            };
        }
    }

    public string ProviderLabel
    {
        get
        {
            if (IsLocal)
            {
                return Localization.Workspace.LocalGitGroup;
            }

            return Provider switch
            {
                RepositoryPlatform.GitHub => "GitHub",
                RepositoryPlatform.GitLab => "GitLab",
                _ => Server,
            };
        }
    }

    public string Tooltip
    {
        get
        {
            if (IsLocal)
            {
                return Localization.Workspace.LocalGitGroup;
            }

            if (!string.IsNullOrWhiteSpace(Server) && Provider is not null)
            {
                return $"{ProviderLabel} · {Server}/{NamespacePath}";
            }

            return !string.IsNullOrWhiteSpace(Server) ? $"{Server}/{NamespacePath}" : NamespacePath;
        }
    }

    public string DisplayPath
    {
        get
        {
            return IsLocal ? Name : NamespacePath.Replace("/", " / ", StringComparison.Ordinal);
        }
    }

    public bool HasSameStructure(WorkspaceProjectGroup other)
    {
        return string.Equals(Key, other.Key, StringComparison.Ordinal)
            && string.Equals(Name, other.Name, StringComparison.Ordinal)
            && string.Equals(Tooltip, other.Tooltip, StringComparison.Ordinal)
            && Icon == other.Icon
            && string.Equals(DisplayPath, other.DisplayPath, StringComparison.Ordinal)
            && IsLocal == other.IsLocal
            && Subgroups.Count == other.Subgroups.Count
            && Projects.Count == other.Projects.Count
            && Subgroups.Zip(other.Subgroups).All(pair => pair.First.HasSameStructure(pair.Second))
            && Projects.Zip(other.Projects).All(pair => pair.First.HasSameStructure(pair.Second));
    }
}