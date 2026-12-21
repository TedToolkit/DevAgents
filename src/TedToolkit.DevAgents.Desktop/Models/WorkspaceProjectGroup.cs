// -----------------------------------------------------------------------
// <copyright file="WorkspaceProjectGroup.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Material.Icons;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Desktop.ViewModels;

namespace TedToolkit.DevAgents.Desktop.Models;

internal sealed class WorkspaceProjectGroup(string key, string name, RepositoryPlatform? provider, string server,
    string namespacePath, bool isLocal, IReadOnlyList<WorkspaceProjectGroup> subgroups,
    IReadOnlyList<WorkspaceProjectEntry> projects)
{
    public string Key { get; } = key;

    public string Name { get; } = name;

    public RepositoryPlatform? Provider { get; } = provider;

    public string Server { get; } = server;

    public string NamespacePath { get; } = namespacePath;

    public bool IsLocal { get; } = isLocal;

    public IReadOnlyList<WorkspaceProjectGroup> Subgroups { get; } = subgroups;

    public IReadOnlyList<WorkspaceProjectEntry> Projects { get; } = projects;

    /// <summary>
    /// Mixed navigation nodes that support item lookup across sibling collections.
    /// </summary>
    public object[] Children { get; } = [.. subgroups, .. projects,];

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
            return AllProjects.Count();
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

            if (NamespacePath.Contains('/', StringComparison.Ordinal))
            {
                return MaterialIconKind.FolderOutline;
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