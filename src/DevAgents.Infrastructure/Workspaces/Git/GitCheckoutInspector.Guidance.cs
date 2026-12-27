// -----------------------------------------------------------------------
// <copyright file="GitCheckoutInspector.Guidance.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Projects;
using DevAgents.Application.Workspaces;

using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Workspaces;

public sealed partial class GitCheckoutInspector
{
    private static readonly ConcurrentDictionary<string, UntrackedStorageEntry> _untrackedStorageCache = new(
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private static readonly ConcurrentDictionary<string, Lazy<Task>> _inFlightUntrackedChecks = new(
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    public async Task<IReadOnlyList<string>> ListBranchesAsync(string checkout, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(checkout) || !Directory.Exists(checkout))
        {
            return Array.Empty<string>();
        }

        var output = await RunAsync(
                checkout,
                ["for-each-ref", "--format=%(refname)", "refs/heads", "refs/remotes",],
                cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(output))
        {
            return Array.Empty<string>();
        }

        var branches = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rawLine in output.Split(['\r', '\n',], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            const string localPrefix = "refs/heads/";
            const string remotePrefix = "refs/remotes/";
            if (line.StartsWith(localPrefix, StringComparison.Ordinal))
            {
                var name = line[localPrefix.Length..];
                if (!string.IsNullOrWhiteSpace(name))
                {
                    branches.Add(name);
                }
            }
            else if (line.StartsWith(remotePrefix, StringComparison.Ordinal))
            {
                var rest = line[remotePrefix.Length..];
                var slashIndex = rest.IndexOf('/', StringComparison.Ordinal);
                if (slashIndex < 0)
                {
                    continue;
                }

                var name = rest[(slashIndex + 1)..];
                if (!string.IsNullOrWhiteSpace(name) && !string.Equals(name, "HEAD", StringComparison.Ordinal))
                {
                    branches.Add(name);
                }
            }
        }

        return branches.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<string> ResolveWorkspaceRootAsync(string root, CancellationToken cancellationToken)
    {
        var path = WorkspacePaths.Resolve(root, ".");
        if (!HasGitMarker(path) || !await IsLinkedWorktreeAsync(path, cancellationToken).ConfigureAwait(false))
        {
            return path;
        }

        var worktrees = await RunAsync(path, ["worktree", "list", "--porcelain", "-z",], cancellationToken).ConfigureAwait(false);
        const string prefix = "worktree ";
        var first = worktrees?.Split('\0', 2)[0];
        if (first?.StartsWith(prefix, StringComparison.Ordinal) != true
            || !Path.IsPathFullyQualified(first[prefix.Length..]))
        {
            throw new InvalidOperationException("Git could not locate the owning repository for the selected worktree.");
        }

        var owner = WorkspacePaths.Resolve(first[prefix.Length..], ".");
        if (!HasGitMarker(owner) || await IsLinkedWorktreeAsync(owner, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The selected worktree has no available independent checkout.");
        }

        var common = await RunAsync(path, ["rev-parse", "--path-format=absolute", "--git-common-dir",], cancellationToken)
            .ConfigureAwait(false);
        var ownerCommon = await RunAsync(owner, ["rev-parse", "--path-format=absolute", "--git-common-dir",], cancellationToken)
            .ConfigureAwait(false);
        if (common is null || ownerCommon is null || !Path.IsPathFullyQualified(common.TrimEnd('\n'))
            || !Path.IsPathFullyQualified(ownerCommon.TrimEnd('\n'))
            || Path.GetRelativePath(WorkspacePaths.Resolve(common.TrimEnd('\n'), "."),
                WorkspacePaths.Resolve(ownerCommon.TrimEnd('\n'), ".")) != ".")
        {
            throw new InvalidOperationException("The selected worktree and its owning repository could not be matched.");
        }

        return owner;
    }

    internal static async Task RequireUntrackedProjectStorageAsync(string checkout, CancellationToken cancellationToken)
    {
        var path = WorkspacePaths.Resolve(checkout, ".");
        var fingerprint = ReadUntrackedStorageFingerprint(path);
        if (fingerprint is { } current
            && _untrackedStorageCache.TryGetValue(path, out var cached)
            && cached == current)
        {
            return;
        }

        var entry = _inFlightUntrackedChecks.GetOrAdd(
            path,
            key => new(() => VerifyUntrackedProjectStorageCoreAsync(key, fingerprint), LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            await entry.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _inFlightUntrackedChecks.TryRemove(new KeyValuePair<string, Lazy<Task>>(path, entry));
        }
    }

    private static async Task VerifyUntrackedProjectStorageCoreAsync(string path, UntrackedStorageEntry? fingerprint)
    {
        if (!HasGitMarker(path) || await IsLinkedWorktreeAsync(path, CancellationToken.None).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The project's DevAgents storage requires an independent Git checkout.");
        }

        var topTask = RunAsync(path, ["rev-parse", "--show-toplevel",], CancellationToken.None);
        var trackedTask = RunAsync(path, ["ls-files", "--", ProjectStoragePaths.DIRECTORY_NAME,], CancellationToken.None);
        await Task.WhenAll(topTask, trackedTask).ConfigureAwait(false);
        var top = await topTask.ConfigureAwait(false);
        if (top is null || Path.GetRelativePath(path, WorkspacePaths.Resolve(top.Trim(), ".")) != ".")
        {
            throw new InvalidOperationException("The project's DevAgents storage requires an independent Git checkout.");
        }

        var tracked = await trackedTask.ConfigureAwait(false);
        if (tracked is "")
        {
            if (fingerprint is { } verified)
            {
                _untrackedStorageCache[path] = verified;
            }

            return;
        }

        throw new InvalidOperationException("The project's DevAgents storage must be inside an available Git checkout and untracked.");
    }

    private static UntrackedStorageEntry? ReadUntrackedStorageFingerprint(string checkoutPath)
    {
        var gitDirectory = new DirectoryInfo(Path.Combine(checkoutPath, ".git"));
        if (!gitDirectory.Exists || gitDirectory.LinkTarget is not null)
        {
            return null;
        }

        var headFile = new FileInfo(Path.Combine(gitDirectory.FullName, "HEAD"));
        if (!headFile.Exists || headFile.LinkTarget is not null)
        {
            return null;
        }

        var indexFile = new FileInfo(Path.Combine(gitDirectory.FullName, "index"));
        if (indexFile.LinkTarget is not null)
        {
            return null;
        }

        return new(
            indexFile.Exists,
            indexFile.Exists ? indexFile.Length : 0L,
            indexFile.Exists ? indexFile.LastWriteTimeUtc.Ticks : 0L,
            headFile.LastWriteTimeUtc.Ticks);
    }

    private static async Task<bool> IsLinkedWorktreeAsync(string directory, CancellationToken cancellationToken)
    {
        var gitMarker = Path.Combine(directory, ".git");
        if (Directory.Exists(gitMarker))
        {
            return false;
        }

        if (File.Exists(gitMarker))
        {
            var text = (await File.ReadAllTextAsync(gitMarker, cancellationToken).ConfigureAwait(false)).Trim();
            if (text.StartsWith("gitdir:", StringComparison.OrdinalIgnoreCase))
            {
                var target = text["gitdir:".Length..].Trim();
                if (!string.IsNullOrEmpty(target))
                {
                    var resolved = Path.IsPathFullyQualified(target)
                        ? target
                        : Path.GetFullPath(Path.Combine(directory, target));
                    if (File.Exists(Path.Combine(resolved, "commondir")))
                    {
                        return true;
                    }
                }
            }
        }

        var output = await RunAsync(directory, ["rev-parse", "--path-format=absolute", "--git-dir", "--git-common-dir",],
            cancellationToken).ConfigureAwait(false);
        var lines = output?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines is not { Length: 2, })
        {
            return false;
        }

        return Path.GetRelativePath(Path.GetFullPath(lines[1]), Path.GetFullPath(lines[0])) != ".";
    }

    public async Task<IReadOnlyDictionary<string, string>> ReadGuidanceAsync(string checkout, string branch, string revision,
        CancellationToken cancellationToken)
    {
        var observation = await InspectGuidanceAsync(checkout, branch, revision, cancellationToken).ConfigureAwait(false);
        if (!observation.RevisionAvailable || observation.Files.Any(file => !file.Present))
        {
            throw new InvalidOperationException("Required engineering guidance is unavailable at the target revision.");
        }

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in observation.Files)
        {
            var text = await RunAsync(checkout, ["cat-file", "blob", revision + ":" + file.Path,], cancellationToken).ConfigureAwait(false);
            if (text is null || text.Length > 200_000)
            {
                throw new InvalidOperationException("A required guidance file is unavailable or too large to prepare.");
            }

            result.Add(file.Path, text);
        }

        foreach (var path in new[] { "AGENTS.md", "CLAUDE.md", })
        {
            var entry = await RunAsync(checkout, ["ls-tree", "--full-tree", revision, "--", path,], cancellationToken)
                .ConfigureAwait(false);
            if (entry?.StartsWith("100644 blob ", StringComparison.Ordinal) is true
                || entry?.StartsWith("100755 blob ", StringComparison.Ordinal) is true)
            {
                var text = await RunAsync(checkout, ["cat-file", "blob", revision + ":" + path,], cancellationToken)
                    .ConfigureAwait(false);
                if (text is { Length: <= 200_000, })
                {
                    result.Add(path, text);
                }
            }
        }

        return result;
    }

    public async Task<bool> FetchRevisionAsync(string checkout, Uri repository, string revision, RepositoryPlatform provider,
        string token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        if (!repository.IsAbsoluteUri || ReadRemote("verified", repository.AbsoluteUri) is null || !ShaPattern().IsMatch(revision))
        {
            return false;
        }

        var effectiveAddress = await RunAsync(checkout, ["ls-remote", "--get-url", "--", repository.AbsoluteUri,], cancellationToken)
            .ConfigureAwait(false);
        if (!string.Equals(effectiveAddress?.Trim(), repository.AbsoluteUri, StringComparison.Ordinal))
        {
            return false;
        }

        var environment = new Dictionary<string, string>()
        {
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["GCM_INTERACTIVE"] = "Never",
        };
        var arguments = new List<string>() { "-c", "http.followRedirects=false", "-c", "http.sslVerify=true", "-c", "credential.helper=", };
        if ((repository.Scheme == Uri.UriSchemeHttps || repository.Scheme == Uri.UriSchemeHttp) && !string.IsNullOrWhiteSpace(token))
        {
            var username = provider == RepositoryPlatform.GitHub ? "x-access-token" : "oauth2";
            var header = $"http.{repository.AbsoluteUri}.extraHeader";
            environment["GIT_CONFIG_COUNT"] = "4";
            environment["GIT_CONFIG_KEY_0"] = header;
            environment["GIT_CONFIG_VALUE_0"] = "";
            environment["GIT_CONFIG_KEY_1"] = header;
            environment["GIT_CONFIG_VALUE_1"] = "Authorization: Basic "
                + Convert.ToBase64String(Encoding.UTF8.GetBytes(username + ":" + token));
            environment["GIT_CONFIG_KEY_2"] = $"http.{repository.AbsoluteUri}.followRedirects";
            environment["GIT_CONFIG_VALUE_2"] = "false";
            environment["GIT_CONFIG_KEY_3"] = $"http.{repository.AbsoluteUri}.sslVerify";
            environment["GIT_CONFIG_VALUE_3"] = "true";
        }

        arguments.AddRange(["fetch", "--no-tags", "--no-write-fetch-head", "--no-recurse-submodules", "--no-prune",
            "--no-auto-maintenance", "--refmap=", "--", repository.AbsoluteUri, revision,]);
        return await RunWithInputAsync(checkout, arguments, null, cancellationToken, environment).ConfigureAwait(false) is not null;
    }
}