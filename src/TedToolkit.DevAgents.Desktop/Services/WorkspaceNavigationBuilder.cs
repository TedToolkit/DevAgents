// -----------------------------------------------------------------------
// <copyright file="WorkspaceNavigationBuilder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text.RegularExpressions;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Desktop.Models;
using TedToolkit.DevAgents.Desktop.ViewModels;

namespace TedToolkit.DevAgents.Desktop.Services;

internal static partial class WorkspaceNavigationBuilder
{
    public static WorkspaceProjectEntry CreateEntry(GitCheckout? checkout, ProjectObservation? project)
    {
        var path = checkout?.RelativePath ?? project!.Registration.CheckoutPath;
        var remote = checkout?.Remotes.FirstOrDefault(item => project is not null
            && string.Equals(item.Name, project.Registration.RemoteName, StringComparison.Ordinal))
            ?? checkout?.Remotes.FirstOrDefault(item => item.Name == "origin")
            ?? (checkout?.Remotes.Count == 1 ? checkout.Remotes[0] : null);
        var fullName = project?.Registration.LastKnownFullName ?? remote?.FullName;
        var provider = project?.Registration.Identity.Provider ?? remote?.Platform;
        var server = ResolveServer(project, remote, provider);

        var segments = SplitSegments(fullName);
        if (segments.Length >= 2)
        {
            var group = string.Join('/', segments[..^1]);
            var name = segments[^1];
            return new(name, group, path, checkout, project, provider, server, string.Join('/', segments));
        }

        var fallbackName = path == "."
            ? Localization.Workspace.RepositoryFallbackName
            : Path.GetFileName(path);
        return new(fallbackName, Localization.Workspace.LocalGitGroup, path, checkout, project, provider, server);
    }

    public static Uri? GetRepositoryUrl(WorkspaceProjectEntry? entry)
    {
        if (entry?.FullName is not { } fullName)
        {
            return null;
        }

        var path = string.Join('/', SplitSegments(fullName).Select(Uri.EscapeDataString));
        if (entry.Provider == RepositoryPlatform.GitHub)
        {
            return new($"https://github.com/{path}");
        }

        if (entry.Project?.Registration.Identity is { Provider: RepositoryPlatform.GitLab, } identity)
        {
            var api = identity.ApiBaseUri;
            const string apiSuffix = "/api/v4/";
            var prefix = api.AbsolutePath.EndsWith(apiSuffix, StringComparison.OrdinalIgnoreCase)
                ? api.AbsolutePath[..^apiSuffix.Length] : "";
            return new UriBuilder(api) { Path = $"{prefix}/{path}", }.Uri;
        }

        var remotes = entry.Checkout?.Remotes;
        var remote = remotes?.FirstOrDefault(item => item.Name == "origin")
            ?? (remotes?.Count == 1 ? remotes[0] : null);
        if (remote is null || string.IsNullOrWhiteSpace(entry.Server))
        {
            return null;
        }

        if (Uri.TryCreate(remote.Address, UriKind.Absolute, out var cloneUrl) && cloneUrl.Scheme is "http" or "https")
        {
            return new UriBuilder(cloneUrl.Scheme, cloneUrl.Host, cloneUrl.Port, path).Uri;
        }

        return Uri.TryCreate($"https://{entry.Server}/{path}", UriKind.Absolute, out var url) ? url : null;
    }

    public static IReadOnlyList<WorkspaceProjectGroup> BuildGroups(IReadOnlyList<WorkspaceProjectEntry> entries)
    {
        var roots = new Dictionary<string, GroupBuilder>(StringComparer.OrdinalIgnoreCase);
        GroupBuilder? localGroup = null;

        foreach (var entry in entries)
        {
            var segments = SplitSegments(entry.FullName);
            if (segments.Length < 2)
            {
                localGroup ??= new("local", Localization.Workspace.LocalGitGroup, null, "", "", true);
                localGroup.Projects.Add(entry);
                continue;
            }

            var namespaceSegments = segments[..^1];
            var currentMap = roots;
            var currentPath = "";
            GroupBuilder? currentNode = null;

            foreach (var segment in namespaceSegments)
            {
                currentPath = string.IsNullOrEmpty(currentPath) ? segment : $"{currentPath}/{segment}";
                var key = CreateRemoteGroupKey(entry.Provider, entry.Server, currentPath);
                if (!currentMap.TryGetValue(key, out currentNode))
                {
                    currentNode = new(key, segment, entry.Provider, entry.Server ?? "", currentPath, false);
                    currentMap[key] = currentNode;
                }

                currentMap = currentNode.Subgroups;
            }

            currentNode!.Projects.Add(entry);
        }

        var result = roots.Values
            .Select(builder => builder.Build())
            .OrderBy(group => group.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(group => group.Server, StringComparer.OrdinalIgnoreCase)
            .ThenBy(group => group.ProviderLabel, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (localGroup is not null)
        {
            result.Add(localGroup.Build());
        }

        return result;
    }

    public static WorkspaceProjectGroup? FindOwnerGroup(IReadOnlyList<WorkspaceProjectGroup> roots, WorkspaceProjectEntry entry)
    {
        return roots.SelectMany(group => group.AllGroups)
            .FirstOrDefault(group => group.Projects.Any(project => string.Equals(project.RelativePath, entry.RelativePath,
                StringComparison.Ordinal)));
    }

    public static IReadOnlyList<WorkspaceProjectGroup> GetAncestors(IReadOnlyList<WorkspaceProjectGroup> roots,
        WorkspaceProjectGroup target)
    {
        foreach (var root in roots)
        {
            var path = new List<WorkspaceProjectGroup>();
            if (TryFindPath(root, target, path))
            {
                return path;
            }
        }

        return [];
    }

    public static bool HasSameStructure(IReadOnlyList<WorkspaceProjectGroup> existing,
        IReadOnlyList<WorkspaceProjectGroup> candidate)
    {
        return existing.Count == candidate.Count
            && existing.Zip(candidate).All(pair => pair.First.HasSameStructure(pair.Second));
    }

    public static void UpdateObservations(IReadOnlyList<WorkspaceProjectGroup> existing,
        IReadOnlyList<WorkspaceProjectGroup> candidate)
    {
        var updates = candidate.SelectMany(group => group.AllProjects)
            .ToDictionary(entry => entry.RelativePath, StringComparer.Ordinal);
        foreach (var entry in existing.SelectMany(group => group.AllProjects))
        {
            if (updates.TryGetValue(entry.RelativePath, out var updated))
            {
                entry.UpdateObservation(updated.Checkout, updated.Project);
            }
        }
    }

    public static IReadOnlyList<WorkspaceProjectGroup> FilterGroups(IReadOnlyList<WorkspaceProjectGroup> roots, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return roots;
        }

        var trimmed = query.Trim();
        return roots.Select(root => FilterGroup(root, trimmed)).OfType<WorkspaceProjectGroup>().ToArray();
    }

    private static WorkspaceProjectGroup? FilterGroup(WorkspaceProjectGroup group, string query)
    {
        if (ContainsQuery(group.Name, query) || ContainsQuery(group.NamespacePath, query)
            || ContainsQuery(group.DisplayPath, query))
        {
            return group;
        }

        var subgroups = group.Subgroups.Select(subgroup => FilterGroup(subgroup, query))
            .OfType<WorkspaceProjectGroup>().ToArray();
        var projects = group.Projects
            .Where(project => ContainsQuery(project.DisplayName, query) || ContainsQuery(project.Name, query)
                || ContainsQuery(project.RelativePath, query) || ContainsQuery(project.FullName, query))
            .ToArray();
        return subgroups.Length == 0 && projects.Length == 0
            ? null
            : new(group.Key, group.Name, group.Provider, group.Server, group.NamespacePath, group.IsLocal, subgroups, projects);
    }

    private static bool ContainsQuery(string? value, string query)
    {
        return value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
    }

    private static string[] SplitSegments(string? fullName)
    {
        return string.IsNullOrWhiteSpace(fullName)
            ? []
            : fullName.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static bool TryFindPath(WorkspaceProjectGroup current, WorkspaceProjectGroup target,
        List<WorkspaceProjectGroup> path)
    {
        path.Add(current);
        if (string.Equals(current.Key, target.Key, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var subgroup in current.Subgroups)
        {
            if (TryFindPath(subgroup, target, path))
            {
                return true;
            }
        }

        path.RemoveAt(path.Count - 1);
        return false;
    }

    private static string CreateRemoteGroupKey(RepositoryPlatform? provider, string? server, string namespacePath)
    {
        var providerPart = provider?.ToString() ?? "";
        var serverPart = server ?? "";
        return $"remote:{providerPart}|{serverPart}|{namespacePath}".ToUpperInvariant();
    }

    private static string ResolveServer(ProjectObservation? project, GitRemote? remote, RepositoryPlatform? provider)
    {
        if (project is not null)
        {
            var host = project.Registration.Identity.ApiBaseUri.Host;
            if (provider == RepositoryPlatform.GitHub && string.Equals(host, "api.github.com", StringComparison.OrdinalIgnoreCase))
            {
                return "github.com";
            }

            return CultureInfo.InvariantCulture.TextInfo.ToLower(host);
        }

        if (!string.IsNullOrWhiteSpace(remote?.Address))
        {
            var parsedHost = ExtractHost(remote.Address);
            if (!string.IsNullOrWhiteSpace(parsedHost))
            {
                return CultureInfo.InvariantCulture.TextInfo.ToLower(parsedHost);
            }
        }

        return provider switch
        {
            RepositoryPlatform.GitHub => "github.com",
            RepositoryPlatform.GitLab => "gitlab.com",
            _ => "",
        };
    }

    public static string InferServerAddress(GitRemote? remote)
    {
        if (remote?.Platform == RepositoryPlatform.GitLab)
        {
            return "https://gitlab.com";
        }

        var address = remote?.Address?.Trim();
        if (string.IsNullOrWhiteSpace(address))
        {
            return "https://gitlab.com";
        }

        var shorthand = ScpRemotePattern().Match(address);
        if (shorthand.Success)
        {
            return $"https://{shorthand.Groups[1].Value}";
        }

        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
        {
            return "https://gitlab.com";
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return uri.IsDefaultPort ? $"{uri.Scheme}://{uri.Host}" : $"{uri.Scheme}://{uri.Host}:{uri.Port}";
        }

        return $"https://{uri.Host}";
    }

    private static string? ExtractHost(string address)
    {
        var shorthand = ScpRemotePattern().Match(address.Trim());
        if (shorthand.Success)
        {
            return shorthand.Groups[1].Value;
        }

        return Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host)
            ? uri.Host
            : null;
    }

    [GeneratedRegex(@"\Agit@([^:/\s]+):([^\s]+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex ScpRemotePattern();

    private sealed class GroupBuilder(string key, string name, RepositoryPlatform? provider, string server,
        string namespacePath, bool isLocal)
    {
        public string Key { get; } = key;

        public string Name { get; } = name;

        public RepositoryPlatform? Provider { get; } = provider;

        public string Server { get; } = server;

        public string NamespacePath { get; } = namespacePath;

        public bool IsLocal { get; } = isLocal;

        public Dictionary<string, GroupBuilder> Subgroups { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<WorkspaceProjectEntry> Projects { get; } = [];

        public WorkspaceProjectGroup Build()
        {
            var subgroups = Subgroups.Values
                .Select(subgroup => subgroup.Build())
                .OrderBy(subgroup => subgroup.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var nameCounts = Projects
                .GroupBy(project => project.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);

            var projects = Projects
                .Select(project => nameCounts[project.Name] > 1
                    ? project.WithDisplayNameOverride($"{project.Name} ({project.RelativePath})")
                    : project)
                .OrderBy(project => project.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(project => project.RelativePath, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            return new(Key, Name, Provider, Server, NamespacePath, IsLocal, subgroups, projects);
        }
    }
}