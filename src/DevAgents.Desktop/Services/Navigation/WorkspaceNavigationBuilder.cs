// -----------------------------------------------------------------------
// <copyright file="WorkspaceNavigationBuilder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Services;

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
        return entry?.FullName is { } fullName ? GetRepositoryUrl(entry, fullName) : null;
    }

    public static Uri? GetBranchUrl(WorkspaceProjectEntry? entry, string? branch)
    {
        if (string.IsNullOrWhiteSpace(branch) || GetRepositoryUrl(entry) is not { } repository)
        {
            return null;
        }

        var escaped = string.Join('/', SplitSegments(branch).Select(Uri.EscapeDataString));
        if (string.IsNullOrEmpty(escaped))
        {
            return null;
        }

        var prefix = repository.AbsolutePath.TrimEnd('/');
        var path = entry?.Provider == RepositoryPlatform.GitLab
            ? $"{prefix}/-/tree/{escaped}"
            : $"{prefix}/tree/{escaped}";
        return new UriBuilder(repository) { Path = path, }.Uri;
    }

    public static Uri? GetCommitUrl(WorkspaceProjectEntry? entry, string? sha)
    {
        if (string.IsNullOrWhiteSpace(sha) || GetRepositoryUrl(entry) is not { } repository)
        {
            return null;
        }

        var escaped = Uri.EscapeDataString(sha.Trim());
        var prefix = repository.AbsolutePath.TrimEnd('/');
        var path = entry?.Provider == RepositoryPlatform.GitLab
            ? $"{prefix}/-/commit/{escaped}"
            : $"{prefix}/commit/{escaped}";
        return new UriBuilder(repository) { Path = path, }.Uri;
    }

    public static Uri? GetCompareUrl(WorkspaceProjectEntry? entry, string? baseSha, string? headSha)
    {
        if (string.IsNullOrWhiteSpace(baseSha)
            || string.IsNullOrWhiteSpace(headSha)
            || string.Equals(baseSha.Trim(), headSha.Trim(), StringComparison.OrdinalIgnoreCase)
            || GetRepositoryUrl(entry) is not { } repository)
        {
            return null;
        }

        var escapedBase = Uri.EscapeDataString(baseSha.Trim());
        var escapedHead = Uri.EscapeDataString(headSha.Trim());
        var prefix = repository.AbsolutePath.TrimEnd('/');
        var path = entry?.Provider == RepositoryPlatform.GitLab
            ? $"{prefix}/-/compare/{escapedBase}...{escapedHead}"
            : $"{prefix}/compare/{escapedBase}...{escapedHead}";
        return new UriBuilder(repository) { Path = path, }.Uri;
    }

    public static Uri? GetBlobUrl(WorkspaceProjectEntry? entry, string? revision, string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(revision)
            || string.IsNullOrWhiteSpace(relativePath)
            || GetRepositoryUrl(entry) is not { } repository)
        {
            return null;
        }

        var escapedRevision = string.Join('/', SplitSegments(revision).Select(Uri.EscapeDataString));
        var escapedPath = string.Join('/', SplitSegments(relativePath).Select(Uri.EscapeDataString));
        if (string.IsNullOrEmpty(escapedRevision) || string.IsNullOrEmpty(escapedPath))
        {
            return null;
        }

        var prefix = repository.AbsolutePath.TrimEnd('/');
        var path = entry?.Provider == RepositoryPlatform.GitLab
            ? $"{prefix}/-/blob/{escapedRevision}/{escapedPath}"
            : $"{prefix}/blob/{escapedRevision}/{escapedPath}";
        return new UriBuilder(repository) { Path = path, }.Uri;
    }

    public static Uri? GetGroupUrl(WorkspaceProjectGroup? group)
    {
        return group is { IsLocal: false, } ? group.AllProjects.Select(entry => GetRepositoryUrl(entry, group.NamespacePath))
            .FirstOrDefault(url => url is not null) : null;
    }

    public static string GetGroupDirectory(WorkspaceProjectGroup group, string root)
    {
        root = Path.GetFullPath(root);
        var parents = group.AllProjects.Select(entry =>
            Path.GetDirectoryName(Path.GetFullPath(entry.RelativePath, root)) is { } parent && ContainsDirectory(root, parent)
                ? parent : root).ToArray();
        var common = parents.FirstOrDefault() ?? root;
        foreach (var parent in parents.Skip(1))
        {
            while (!ContainsDirectory(common, parent))
            {
                common = Path.GetDirectoryName(common) ?? root;
            }
        }

        return common;
    }

    private static bool ContainsDirectory(string root, string directory)
    {
        var relative = Path.GetRelativePath(root, directory);
        return relative != ".." && !Path.IsPathRooted(relative)
            && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static Uri? GetRepositoryUrl(WorkspaceProjectEntry entry, string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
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

    public static IReadOnlyList<WorkspaceProjectGroup> BuildGroups(IReadOnlyList<GitCheckout> checkouts,
        IReadOnlyList<ProjectObservation> projects)
    {
        var byPath = projects.ToDictionary(project => project.Registration.CheckoutPath, StringComparer.Ordinal);
        var entries = checkouts.Select(checkout => CreateEntry(checkout, byPath.GetValueOrDefault(checkout.RelativePath))).ToList();
        var included = entries.Where(entry => entry.Project is not null).Select(entry => entry.Project!.Registration.Identity).ToHashSet();
        entries.AddRange(projects.Where(project => !included.Contains(project.Registration.Identity))
            .Select(project => CreateEntry(null, project)));
        return BuildGroups(entries);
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

    public static bool UpdateObservations(IReadOnlyList<WorkspaceProjectGroup> existing, IReadOnlyList<GitCheckout> checkouts,
        IReadOnlyList<ProjectObservation> projects, bool preserveUnobserved = false)
    {
        var byPath = projects.ToDictionary(project => project.Registration.CheckoutPath, StringComparer.Ordinal);
        var checkoutPaths = checkouts.ToDictionary(checkout => checkout.RelativePath, StringComparer.Ordinal);
        var changed = false;
        foreach (var group in existing)
        {
            UpdateGroupObservations(group, checkoutPaths, byPath, preserveUnobserved, ref changed);
        }

        return changed;
    }

    private static bool UpdateGroupObservations(WorkspaceProjectGroup group, IReadOnlyDictionary<string, GitCheckout> checkouts,
        IReadOnlyDictionary<string, ProjectObservation> projects, bool preserveUnobserved, ref bool changed)
    {
        var avatarInputsChanged = false;
        foreach (var entry in group.Projects)
        {
            var checkout = checkouts.GetValueOrDefault(entry.RelativePath) ?? (preserveUnobserved ? entry.Checkout : null);
            var project = projects.GetValueOrDefault(entry.RelativePath) ?? (preserveUnobserved ? entry.Project : null);
            avatarInputsChanged |= !ReferenceEquals(entry.Project?.Presentation?.GroupAvatars, project?.Presentation?.GroupAvatars);
            entry.UpdateObservation(checkout, project);
        }

        foreach (var subgroup in group.Subgroups)
        {
            avatarInputsChanged |= UpdateGroupObservations(subgroup, checkouts, projects, preserveUnobserved, ref changed);
        }

        if (avatarInputsChanged)
        {
            changed |= group.RefreshPresentation();
        }

        return avatarInputsChanged;
    }

    public static IReadOnlyList<WorkspaceProjectGroup> RetainDiscoveredGroups(IReadOnlyList<WorkspaceProjectGroup> previous,
        IReadOnlyList<WorkspaceProjectGroup> incoming)
    {
        var discovered = incoming.SelectMany(group => group.AllProjects).ToDictionary(entry => entry.RelativePath, StringComparer.Ordinal);
        var priorPaths = previous.SelectMany(group => group.AllProjects).ToDictionary(entry => entry.RelativePath, StringComparer.Ordinal);
        if (priorPaths.Keys.All(discovered.ContainsKey) && !discovered.Values.Any(entry => entry.Project is null
                && priorPaths.GetValueOrDefault(entry.RelativePath)?.Project is not null))
        {
            return incoming;
        }

        var retained = priorPaths.Values.Where(entry => !discovered.ContainsKey(entry.RelativePath));
        var combined = discovered.Values.Concat(retained).Select(entry =>
        {
            if (discovered.ContainsKey(entry.RelativePath) && entry.Project is not null)
            {
                return entry;
            }

            var previousProject = priorPaths.GetValueOrDefault(entry.RelativePath)?.Project;
            var preview = previousProject is { } project ? project with
            {
                IsStartupPreview = true,
                Issues = project.Issues.State == IssueSyncState.Fresh
                    ? project.Issues with { State = IssueSyncState.Stale, } : project.Issues,
            } : null;
            return CreateEntry(entry.Checkout, preview);
        });
        return BuildGroups(combined.ToArray());
    }

    public static IReadOnlyList<WorkspaceProjectGroup> MergeGroups(IReadOnlyList<WorkspaceProjectGroup> existing,
        IReadOnlyList<WorkspaceProjectGroup> incoming)
    {
        var byKey = existing.SelectMany(group => group.AllGroups).ToDictionary(group => group.Key, StringComparer.OrdinalIgnoreCase);
        var projects = existing.SelectMany(group => group.AllProjects)
            .ToDictionary(project => project.RelativePath, StringComparer.Ordinal);
        return MergeGroupTree(incoming, byKey, projects);
    }

    private static WorkspaceProjectGroup[] MergeGroupTree(IReadOnlyList<WorkspaceProjectGroup> incoming,
        IReadOnlyDictionary<string, WorkspaceProjectGroup> groups, IReadOnlyDictionary<string, WorkspaceProjectEntry> projects)
    {
        return incoming.Select(group =>
        {
            var current = groups.GetValueOrDefault(group.Key) ?? group;
            var updated = group.Projects.Select(project =>
            {
                if (!projects.TryGetValue(project.RelativePath, out var previous))
                {
                    return project;
                }

                previous.UpdateFrom(project);
                return previous;
            }).ToArray();
            current.UpdateName(group.Name);
            current.UpdateChildren(MergeGroupTree(group.Subgroups, groups, projects), updated);
            return current;
        }).ToArray();
    }

    public static void Reconcile<T>(ObservableCollection<T> current, IReadOnlyList<T> desired)
    {
        if (current.SequenceEqual(desired))
        {
            return;
        }

        var desiredItems = desired.ToHashSet();
        for (var index = current.Count - 1; index >= 0; index--)
        {
            if (!desiredItems.Contains(current[index]))
            {
                current.RemoveAt(index);
            }
        }

        for (var index = 0; index < desired.Count; index++)
        {
            if (index < current.Count && EqualityComparer<T>.Default.Equals(current[index], desired[index]))
            {
                continue;
            }

            var existingIndex = current.IndexOf(desired[index]);
            if (existingIndex < 0)
            {
                current.Insert(index, desired[index]);
            }
            else if (existingIndex != index)
            {
                current.Move(existingIndex, index);
            }
        }
    }

    public static void ReconcileByKey<T, TKey>(
        ObservableCollection<T> current,
        IReadOnlyList<T> desired,
        Func<T, TKey> keySelector)
        where TKey : notnull
    {
        if (current.SequenceEqual(desired))
        {
            return;
        }

        var desiredKeys = desired.Select(keySelector).ToHashSet();
        for (var index = current.Count - 1; index >= 0; index--)
        {
            if (!desiredKeys.Contains(keySelector(current[index])))
            {
                current.RemoveAt(index);
            }
        }

        var comparer = EqualityComparer<TKey>.Default;
        for (var index = 0; index < desired.Count; index++)
        {
            var item = desired[index];
            var key = keySelector(item);
            if (index < current.Count && comparer.Equals(keySelector(current[index]), key))
            {
                if (!EqualityComparer<T>.Default.Equals(current[index], item))
                {
                    current[index] = item;
                }

                continue;
            }

            var existingIndex = -1;
            for (var scan = index + 1; scan < current.Count; scan++)
            {
                if (comparer.Equals(keySelector(current[scan]), key))
                {
                    existingIndex = scan;
                    break;
                }
            }

            if (existingIndex < 0)
            {
                current.Insert(index, item);
            }
            else
            {
                current.Move(existingIndex, index);
                if (!EqualityComparer<T>.Default.Equals(current[index], item))
                {
                    current[index] = item;
                }
            }
        }
    }

    public static IReadOnlyList<WorkspaceProjectGroup> FilterGroups(IReadOnlyList<WorkspaceProjectGroup> roots, string? query,
        IReadOnlyList<WorkspaceProjectGroup>? previous = null)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return roots;
        }

        var trimmed = query.Trim();
        return roots.Select(root => FilterGroup(root, trimmed, previous?.FirstOrDefault(group => group.Key == root.Key)))
            .OfType<WorkspaceProjectGroup>().ToArray();
    }

    private static WorkspaceProjectGroup? FilterGroup(WorkspaceProjectGroup group, string query, WorkspaceProjectGroup? previous)
    {
        if (ContainsQuery(group.Name, query) || ContainsQuery(group.NamespacePath, query)
            || ContainsQuery(group.DisplayPath, query))
        {
            return group;
        }

        var subgroups = group.Subgroups.Select(subgroup => FilterGroup(subgroup, query,
                previous?.Subgroups.FirstOrDefault(child => child.Key == subgroup.Key)))
            .OfType<WorkspaceProjectGroup>().ToArray();
        var projects = group.Projects
            .Where(project => ContainsQuery(project.DisplayName, query) || ContainsQuery(project.Name, query)
                || ContainsQuery(project.RelativePath, query) || ContainsQuery(project.FullName, query))
            .ToArray();
        if (subgroups.Length == 0 && projects.Length == 0)
        {
            return null;
        }

        if (previous is not null && !ReferenceEquals(group, previous))
        {
            previous.UpdateName(group.Name);
            previous.UpdateChildren(subgroups, projects);
            return previous;
        }

        var filtered = new WorkspaceProjectGroup(group.Key, group.Name, group.Provider, group.Server, group.NamespacePath, group.IsLocal,
            subgroups, projects);
        filtered.RefreshPresentation();
        return filtered;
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
            var identity = project.Registration.Identity;
            return RepositoryIdentity.ServerLabel(identity.Provider, identity.ApiBaseUri);
        }

        if (!string.IsNullOrWhiteSpace(remote?.Address))
        {
            if (Uri.TryCreate(remote.Address, UriKind.Absolute, out var remoteUri) && remoteUri.Scheme is "http" or "https")
            {
                return remoteUri.Authority;
            }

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