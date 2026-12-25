// -----------------------------------------------------------------------
// <copyright file="GitCheckoutInspector.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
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

[Singleton<IGitCheckoutInspector>]
public sealed partial class GitCheckoutInspector(
    IOptions<ProviderClientOptions>? providerOptions = null,
    IOptions<WorkspaceServiceOptions>? workspaceOptions = null) : IGitCheckoutInspector
{
    private static TimeSpan _defaultGitTimeout = new ProviderClientOptions().GitCommandTimeout;

    private readonly WorkspaceServiceOptions _workspaceOptions = InitOptions(workspaceOptions?.Value, providerOptions?.Value);

    private static WorkspaceServiceOptions InitOptions(
        WorkspaceServiceOptions? workspaceOptions,
        ProviderClientOptions? providerOptions)
    {
        _defaultGitTimeout = (providerOptions ?? new()).GitCommandTimeout;
        return workspaceOptions ?? new();
    }

    private static readonly string[] _requiredPaths =
    [
        "docs/product/README.md",
        "docs/principles/README.md",
        "docs/architecture/README.md",
        "docs/development/commits.md",
        "docs/development/verification.md",
        "build/verify.ps1",
    ];

    private static readonly SemaphoreSlim _processConcurrency = new(Math.Clamp(Environment.ProcessorCount * 2, 8, 24),
        Math.Clamp(Environment.ProcessorCount * 2, 8, 24));

    private static readonly ConcurrentDictionary<string, UntrackedStorageEntry> _untrackedStorageCache = new(
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private static readonly HashSet<string> _skippedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin",
        "obj",
        "node_modules",
        ".vs",
        ".idea",
        "artifacts",
        "output",
        "TestResults",
        "packages",
        "target",
        "dist",
        "build",
        ".venv",
        "venv",
        "vendor",
        ".gradle",
        ".cache",
        "__pycache__",
        ".next",
        ".nuxt",
        ".tox",
        ".pytest_cache",
        ProjectStoragePaths.DIRECTORY_NAME,
    };

    public async Task<PlanningCheckout> OpenPlanningCheckoutAsync(string checkout, string revision, CancellationToken cancellationToken)
    {
        if (!ShaPattern().IsMatch(revision))
        {
            throw new InvalidOperationException("Planning requires an exact verified commit revision.");
        }

        await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);
        var parent = ProjectStoragePaths.SubdirectoryFor(checkout, "worktrees");
        Directory.CreateDirectory(parent);
        var directory = Path.Combine(parent, "prepare-" + Guid.NewGuid().ToString("N"));
        var hooks = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
        try
        {
            if (await RunAsync(checkout, ["--no-replace-objects", "--no-lazy-fetch", "-c", $"core.hooksPath={hooks}",
                    "worktree", "add", "--detach", "--", directory, revision,], cancellationToken).ConfigureAwait(false) is null)
            {
                throw new InvalidOperationException("The verified planning revision could not be opened in an isolated checkout.");
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or OperationCanceledException)
        {
            _ = await RunAsync(checkout, ["worktree", "remove", "--force", "--", directory,], CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        return new(directory, async () =>
        {
            if (await RunAsync(checkout, ["worktree", "remove", "--force", "--", directory,], CancellationToken.None)
                    .ConfigureAwait(false) is null)
            {
                throw new InvalidOperationException("The temporary planning checkout could not be removed.");
            }
        });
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

    public Task<IReadOnlyList<GitCheckout>> PreviewAsync(string root, CancellationToken cancellationToken)
    {
        return PreviewAsync(root, null, cancellationToken);
    }

    public Task<IReadOnlyList<GitCheckout>> PreviewAsync(string root, IProgress<GitCheckout>? progress, CancellationToken cancellationToken)
    {
        return Task.Run<IReadOnlyList<GitCheckout>>(() =>
        {
            var checkoutRoot = WorkspacePaths.Resolve(root, ".");
            return FindCheckouts(checkoutRoot, cancellationToken).Select(directory => progress is null
                    ? TryPreviewCheckout(checkoutRoot, directory) : PreviewCheckout(checkoutRoot, directory, progress))
                .OfType<GitCheckout>().ToArray();
        }, cancellationToken);
    }

    public Task<IReadOnlyList<GitCheckout>> DiscoverAsync(string root, CancellationToken cancellationToken)
    {
        return DiscoverAsync(root, null, cancellationToken);
    }

    public Task<IReadOnlyList<GitCheckout>> DiscoverAsync(string root, IProgress<GitCheckout>? progress,
        CancellationToken cancellationToken)
    {
        return Task.Run<IReadOnlyList<GitCheckout>>(async () =>
        {
            var checkoutRoot = WorkspacePaths.Resolve(root, ".");
            var discovered = new ConcurrentBag<GitCheckout>();
            var candidates = FindCheckouts(checkoutRoot, cancellationToken)
                .Select(directory => (Directory: directory, Preview: PreviewCheckout(checkoutRoot, directory, progress)));

            var parallelOptions = new ParallelOptions()
            {
                CancellationToken = cancellationToken,
                MaxDegreeOfParallelism = _workspaceOptions.ResolveParallelism(),
            };
            await Parallel.ForEachAsync(candidates, parallelOptions, async (candidate, token) =>
            {
                try
                {
                    if (await IsLinkedWorktreeAsync(candidate.Directory, token).ConfigureAwait(false))
                    {
                        return;
                    }

                    var inspected = await InspectAsync(checkoutRoot, candidate.Directory, token).ConfigureAwait(false);
                    discovered.Add(inspected);
                    if (candidate.Preview != inspected)
                    {
                        progress?.Report(inspected);
                    }
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    // An invalid or removed checkout does not prevent sibling discovery.
                }
            }).ConfigureAwait(false);

            return discovered.OrderBy(item => item.RelativePath, StringComparer.OrdinalIgnoreCase).ToArray();
        }, cancellationToken);
    }

    private static GitCheckout? PreviewCheckout(string root, string directory, IProgress<GitCheckout>? progress)
    {
        if (progress is null)
        {
            return null;
        }

        var checkout = TryPreviewCheckout(root, directory);
        if (checkout is not null)
        {
            progress.Report(checkout);
        }

        return checkout;
    }

    private static GitCheckout? TryPreviewCheckout(string root, string directory)
    {
        try
        {
            return TryInspectFast(WorkspacePaths.GetRelative(root, directory), directory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // The verified discovery pass handles checkouts that cannot be previewed.
            return null;
        }
    }

    private static IEnumerable<string> FindCheckouts(string root, CancellationToken cancellationToken)
    {
        var directories = new Stack<string>();
        directories.Push(root);
        var options = new EnumerationOptions()
        {
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        while (directories.TryPop(out var directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(Path.GetFileName(directory), ProjectStoragePaths.DIRECTORY_NAME, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (HasGitMarker(directory))
            {
                yield return directory;
                continue;
            }

            try
            {
                foreach (var child in Directory.EnumerateDirectories(directory, "*", options))
                {
                    if (!_skippedDirectories.Contains(Path.GetFileName(child)))
                    {
                        directories.Push(child);
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A directory may disappear while scanning.
            }
        }
    }

    internal static async Task<string> WorkspaceMetadataDirectoryAsync(string root, CancellationToken cancellationToken)
    {
        var path = WorkspacePaths.Resolve(root, ".");
        if (!HasGitMarker(path))
        {
            return path;
        }

        var top = await RunAsync(path, ["rev-parse", "--show-toplevel",], cancellationToken).ConfigureAwait(false);
        var gitDirectory = await RunAsync(path, ["rev-parse", "--absolute-git-dir",], cancellationToken).ConfigureAwait(false);
        if (top is null || Path.GetRelativePath(path, Path.GetFullPath(top.Trim())) != "."
            || gitDirectory is null || !Directory.Exists(gitDirectory.Trim()))
        {
            throw new InvalidOperationException("Unable to locate the selected checkout's Git metadata directory.");
        }

        var relative = WorkspacePaths.GetRelative(path, Path.GetFullPath(gitDirectory.Trim()));
        if (relative == ".")
        {
            throw new InvalidOperationException("Select a checkout with an independent Git metadata directory.");
        }

        return WorkspacePaths.Resolve(path, relative);
    }

    private static bool HasGitMarker(string directory)
    {
        var marker = Path.Combine(directory, ".git");
        return Directory.Exists(marker) || File.Exists(marker);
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

        if (!HasGitMarker(path) || await IsLinkedWorktreeAsync(path, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The project's DevAgents storage requires an independent Git checkout.");
        }

        var top = await RunAsync(path, ["rev-parse", "--show-toplevel",], cancellationToken).ConfigureAwait(false);
        if (top is null || Path.GetRelativePath(path, WorkspacePaths.Resolve(top.Trim(), ".")) != ".")
        {
            throw new InvalidOperationException("The project's DevAgents storage requires an independent Git checkout.");
        }

        var tracked = await RunAsync(path, ["ls-files", "--", ProjectStoragePaths.DIRECTORY_NAME,], cancellationToken)
            .ConfigureAwait(false);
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

    private readonly record struct UntrackedStorageEntry(
        bool IndexExists,
        long IndexLength,
        long IndexWriteUtcTicks,
        long HeadWriteUtcTicks);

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

    public async Task<GitCheckout> InspectAsync(string root, string checkout, CancellationToken cancellationToken)
    {
        var relative = WorkspacePaths.GetRelative(root, checkout);
        var path = WorkspacePaths.Resolve(root, relative);
        if (TryInspectFast(relative, path) is { } fast)
        {
            return fast;
        }

        var top = await RunAsync(path, ["rev-parse", "--show-toplevel",], cancellationToken).ConfigureAwait(false);
        if (top is null || Path.GetRelativePath(path, Path.GetFullPath(top.Trim())) != ".")
        {
            throw new InvalidDataException("Select the root of an existing non-bare Git checkout.");
        }

        var names = await RunAsync(path, ["remote",], cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("Git could not list the checkout's remotes.");
        var remoteNames = names.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var remotes = new List<GitRemote>();
        foreach (var name in remoteNames)
        {
            var urls = await RunAsync(path, ["remote", "get-url", "--all", "--", name,], cancellationToken).ConfigureAwait(false);
            var list = urls?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (list is { Length: 1, } && ReadRemote(name, list[0]) is { } remote)
            {
                remotes.Add(remote);
            }
        }

        return new(relative, remotes, HasOtherRemotes: remoteNames.Length != remotes.Count);
    }

    public async Task<GitCheckout> ConfigureRemoteAsync(string root, string checkout, RepositoryPlatform provider, string address,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        var remote = ReadRemote("origin", address.Trim());
        if (remote is null || (provider == RepositoryPlatform.GitHub && remote.Platform != RepositoryPlatform.GitHub)
            || (provider == RepositoryPlatform.GitLab && remote.Platform == RepositoryPlatform.GitHub) || !Enum.IsDefined(provider))
        {
            throw new ArgumentException("Enter a repository HTTP, HTTPS, or Git SSH address without credentials.", nameof(address));
        }

        var inspected = await InspectAsync(root, checkout, cancellationToken).ConfigureAwait(false);
        if (inspected.HasConfiguredRemotes)
        {
            if (inspected.Remotes.Any(item => item.Address == remote.Address))
            {
                return inspected;
            }

            throw new InvalidOperationException("The checkout already has a Git remote. Existing remote configuration is preserved.");
        }

        var path = WorkspacePaths.Resolve(root, inspected.RelativePath);
        var common = await RunAsync(path, ["rev-parse", "--path-format=absolute", "--git-common-dir",], cancellationToken)
            .ConfigureAwait(false);
        if (common is null || !Directory.Exists(common.Trim()))
        {
            throw new InvalidOperationException("The checkout Git configuration directory is unavailable.");
        }

        var metadata = WorkspacePaths.Resolve(root, WorkspacePaths.GetRelative(root, common.Trim()));
        var configuration = new FileInfo(Path.Combine(metadata, "config"));
        if (!configuration.Exists || configuration.LinkTarget is not null)
        {
            throw new InvalidOperationException("The checkout Git configuration must be an ordinary file.");
        }

        var confirmed = await RunAsync(path, ["rev-parse", "--path-format=absolute", "--git-common-dir",], cancellationToken)
            .ConfigureAwait(false);
        if (confirmed is null || WorkspacePaths.Resolve(root, WorkspacePaths.GetRelative(root, confirmed.Trim())) != metadata
            || await RunAsync(path, ["--git-dir", metadata, "remote",], cancellationToken).ConfigureAwait(false) is not "")
        {
            throw new InvalidOperationException("The checkout Git configuration changed. Refresh Git projects and try again.");
        }

        if (await RunAsync(path, ["--git-dir", metadata, "remote", "add", "--", "origin", remote.Address!,], cancellationToken)
            .ConfigureAwait(false) is null)
        {
            throw new InvalidOperationException("Git could not configure origin. Recheck the current remotes.");
        }

        return await InspectAsync(root, checkout, cancellationToken).ConfigureAwait(false);
    }

    private static GitRemote? ReadRemote(string name, string address)
    {
        if (address.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)))
        {
            return null;
        }

        var shorthand = ScpRemotePattern().Match(address);
        var uriAddress = shorthand.Success ? $"ssh://git@{shorthand.Groups[1].Value}/{shorthand.Groups[2].Value}" : address;
        if (!Uri.TryCreate(uriAddress, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host)
            || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            return null;
        }

        var isHttpOrHttps = uri.Scheme == Uri.UriSchemeHttps
            || (uri.Scheme == Uri.UriSchemeHttp && !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase));
        var isSsh = uri.Scheme == "ssh" && uri.UserInfo == "git";
        if ((!isHttpOrHttps || uri.UserInfo.Length != 0) && !isSsh)
        {
            return null;
        }

        var path = uri.AbsolutePath.Trim('/');
        if (!RepositoryPathPattern().IsMatch(path) || path.Split('/').Any(segment => segment is "." or ".."))
        {
            return null;
        }

        var fullName = path.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? path[..^4] : path;
        if (fullName.EndsWith('/', StringComparison.Ordinal))
        {
            return null;
        }

        if (string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
        {
            return GitHubFullName(address) is { } github ? new(name, github, RepositoryPlatform.GitHub, address) : null;
        }

        var platform = string.Equals(uri.Host, "gitlab.com", StringComparison.OrdinalIgnoreCase)
            ? RepositoryPlatform.GitLab : (RepositoryPlatform?)null;
        return new(name, fullName, platform, address);
    }

    [GeneratedRegex(@"\Agit@([^:/\s]+):([^\s]+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex ScpRemotePattern();

    [GeneratedRegex(@"\A(?:[A-Za-z0-9_.-]+/)+[A-Za-z0-9_.-]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex RepositoryPathPattern();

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

    public async Task<GuidanceObservation> InspectGuidanceAsync(string checkout, string branch, string revision,
        CancellationToken cancellationToken)
    {
        if (!ShaPattern().IsMatch(revision)
            || await RunAsync(checkout, ["cat-file", "-t", revision,], cancellationToken).ConfigureAwait(false) is not "commit\n")
        {
            return new(branch, revision, false, []);
        }

        var treeOutput = await RunAsync(checkout, ["ls-tree", "--full-tree", revision, "--", .. _requiredPaths,],
            cancellationToken).ConfigureAwait(false);
        if (treeOutput is null)
        {
            return new(branch, revision, false, []);
        }

        var entries = new Dictionary<string, (string Mode, string Type, string Sha)>(StringComparer.Ordinal);
        foreach (var line in treeOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = line.IndexOf('\t', StringComparison.Ordinal);
            if (tab <= 0)
            {
                return new(branch, revision, false, []);
            }

            var header = line[..tab].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (header.Length != 3)
            {
                return new(branch, revision, false, []);
            }

            entries[line[(tab + 1)..]] = (header[0], header[1], header[2]);
        }

        var files = new List<GuidanceFile>(_requiredPaths.Length);
        var objectIds = new List<string>(_requiredPaths.Length);
        foreach (var path in _requiredPaths)
        {
            if (entries.TryGetValue(path, out var item)
                && item.Type == "blob"
                && item.Mode is "100644" or "100755")
            {
                if (!ShaPattern().IsMatch(item.Sha))
                {
                    return new(branch, revision, false, []);
                }

                objectIds.Add(item.Sha);
                files.Add(new(path, true));
            }
            else
            {
                files.Add(new(path, false));
            }
        }

        if (objectIds.Count > 0)
        {
            var batchInput = string.Join('\n', objectIds) + "\n";
            var typesOutput = await RunWithInputAsync(checkout, ["cat-file", "--batch-check=%(objecttype)",],
                batchInput, cancellationToken).ConfigureAwait(false);
            var typeLines = typesOutput?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (typeLines is null || typeLines.Length != objectIds.Count || typeLines.Any(type => type != "blob"))
            {
                return new(branch, revision, false, []);
            }
        }

        return new(branch, revision, true, files);
    }

    public Task<string?> ResolveLocalBranchRevisionAsync(string checkout, string branch, string? remoteName,
        in CancellationToken cancellationToken)
    {
        return ResolveLocalBranchRevisionCoreAsync(checkout, branch, remoteName, cancellationToken);
    }

    private static async Task<string?> ResolveLocalBranchRevisionCoreAsync(string checkout, string branch, string? remoteName,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(branch))
        {
            return null;
        }

        var trimmed = branch.Trim();
        var candidates = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(remoteName))
        {
            candidates.Add($"refs/remotes/{remoteName}/{trimmed}^{{commit}}");
        }

        candidates.Add($"refs/heads/{trimmed}^{{commit}}");
        foreach (var candidate in candidates)
        {
            var resolved = await RunAsync(checkout, ["rev-parse", "--verify", "--quiet", candidate,], cancellationToken)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                var sha = resolved.Trim();
                if (ShaPattern().IsMatch(sha))
                {
                    return sha;
                }
            }
        }

        return null;
    }

    public async Task<ProjectSetupObservation> InspectProjectSetupAsync(string checkout, string branch, string revision,
        ProjectSetupConfiguration? savedConfiguration, CancellationToken cancellationToken,
        string? defaultBranch = null, string? remoteName = null)
    {
        var effectiveDefaultBranch = string.IsNullOrWhiteSpace(defaultBranch) ? branch : defaultBranch;
        var availableBranches = await ListAvailableBranchesAsync(
            checkout, effectiveDefaultBranch, remoteName, savedConfiguration, cancellationToken).ConfigureAwait(false);
        var hasSaved = savedConfiguration is not null;
        var baseConfig = savedConfiguration ?? ProjectSetupConfiguration.Empty;
        var resolvedBase = baseConfig.ResolveForBranch(branch, effectiveDefaultBranch);
        if (!ShaPattern().IsMatch(revision)
            || await RunAsync(checkout, ["cat-file", "-t", revision,], cancellationToken).ConfigureAwait(false) is not "commit\n")
        {
            var emptyCategories = Enum.GetValues<ProjectContextCategory>()
                .Select(category => new ProjectContextCategoryObservation(category, [], [],
                    ProjectContextMapBuilder.NormalizePrompt(resolvedBase.PromptFor(category))))
                .ToArray();
            var unavailableMap = ProjectContextMapBuilder.BuildContextMap(branch, revision, false,
                resolvedBase.VerificationScript, false, emptyCategories, resolvedBase.VerificationPrompt);
            var unavailableDigest = ProjectContextMapBuilder.ComputeContextDigest(branch, revision, resolvedBase,
                resolvedBase.VerificationScript, null, emptyCategories);
            return new(branch, revision, false, hasSaved, baseConfig, resolvedBase.VerificationScript, false, null,
                emptyCategories, unavailableMap, unavailableDigest, effectiveDefaultBranch, availableBranches);
        }

        var blobs = await ReadTreeBlobsAsync(checkout, revision, cancellationToken).ConfigureAwait(false);
        if (blobs is null)
        {
            var emptyCategories = Enum.GetValues<ProjectContextCategory>()
                .Select(category => new ProjectContextCategoryObservation(category, [], [],
                    ProjectContextMapBuilder.NormalizePrompt(resolvedBase.PromptFor(category))))
                .ToArray();
            var unavailableMap = ProjectContextMapBuilder.BuildContextMap(branch, revision, false,
                resolvedBase.VerificationScript, false, emptyCategories, resolvedBase.VerificationPrompt);
            var unavailableDigest = ProjectContextMapBuilder.ComputeContextDigest(branch, revision, resolvedBase,
                resolvedBase.VerificationScript, null, emptyCategories);
            return new(branch, revision, false, hasSaved, baseConfig, resolvedBase.VerificationScript, false, null,
                emptyCategories, unavailableMap, unavailableDigest, effectiveDefaultBranch, availableBranches);
        }

        var allPaths = blobs.Keys.OrderBy(path => path, StringComparer.Ordinal).ToArray();
        var fullConfig = savedConfiguration ?? ProjectContextMapBuilder.DetectDefaults(allPaths);
        var effectiveConfig = fullConfig.ResolveForBranch(branch, effectiveDefaultBranch);

        var scriptPath = string.IsNullOrWhiteSpace(effectiveConfig.VerificationScript)
            ? null : effectiveConfig.VerificationScript.Trim().Replace('\\', '/');
        string? scriptBlobSha = null;
        var scriptPresent = scriptPath is not null
            && GitIgnoreMatcher.IsSafeRelativePath(scriptPath)
            && blobs.TryGetValue(scriptPath, out scriptBlobSha);

        var categoryMatches = new Dictionary<ProjectContextCategory, GitIgnoreMatchResult>();
        var previewPaths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var category in Enum.GetValues<ProjectContextCategory>())
        {
            var result = GitIgnoreMatcher.Match(allPaths, effectiveConfig.PatternsFor(category));
            categoryMatches[category] = result;
            foreach (var path in result.MatchedPaths.Take(GitIgnoreMatcher.LAYER0_ENTRY_CAP))
            {
                previewPaths.Add(path);
            }
        }

        var metadata = await ReadBlobMetadataAsync(checkout, revision, previewPaths, blobs, cancellationToken)
            .ConfigureAwait(false);

        var categoryObservations = new List<ProjectContextCategoryObservation>();
        foreach (var category in Enum.GetValues<ProjectContextCategory>())
        {
            var result = categoryMatches[category];
            var matches = new List<ProjectContextMatch>(result.MatchedPaths.Count);
            foreach (var path in result.MatchedPaths)
            {
                var sha = blobs[path];
                if (metadata.TryGetValue(path, out var info))
                {
                    matches.Add(new(path, sha, info.Title, info.IsBinary, info.IsOversized));
                }
                else
                {
                    matches.Add(new(path, sha));
                }
            }

            categoryObservations.Add(new(category, matches, result.Warnings,
                ProjectContextMapBuilder.NormalizePrompt(effectiveConfig.PromptFor(category))));
        }

        var contextMap = ProjectContextMapBuilder.BuildContextMap(branch, revision, true,
            scriptPath, scriptPresent, categoryObservations, effectiveConfig.VerificationPrompt);
        var digest = ProjectContextMapBuilder.ComputeContextDigest(branch, revision, effectiveConfig,
            scriptPath, scriptBlobSha, categoryObservations);
        return new(branch, revision, true, hasSaved, fullConfig, scriptPath, scriptPresent, scriptBlobSha,
            categoryObservations, contextMap, digest, effectiveDefaultBranch, availableBranches);
    }

    private static async Task<IReadOnlyList<string>> ListAvailableBranchesAsync(string checkout, string defaultBranch,
        string? remoteName, ProjectSetupConfiguration? config, CancellationToken cancellationToken)
    {
        var branches = new HashSet<string>(StringComparer.Ordinal);
        var output = await RunAsync(checkout, ["for-each-ref", "--format=%(refname)", "refs/heads", "refs/remotes",],
            cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(output))
        {
            var remotePrefix = string.IsNullOrWhiteSpace(remoteName) ? null : $"refs/remotes/{remoteName}/";
            foreach (var rawLine in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (rawLine.StartsWith("refs/heads/", StringComparison.Ordinal))
                {
                    var name = rawLine["refs/heads/".Length..];
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        branches.Add(name);
                    }
                }
                else if (remotePrefix is not null && rawLine.StartsWith(remotePrefix, StringComparison.Ordinal))
                {
                    var name = rawLine[remotePrefix.Length..];
                    if (!string.IsNullOrWhiteSpace(name) && !string.Equals(name, "HEAD", StringComparison.Ordinal))
                    {
                        branches.Add(name);
                    }
                }
                else if (remotePrefix is null && rawLine.StartsWith("refs/remotes/", StringComparison.Ordinal))
                {
                    var rest = rawLine["refs/remotes/".Length..];
                    var slash = rest.IndexOf('/', StringComparison.Ordinal);
                    if (slash > 0 && slash + 1 < rest.Length)
                    {
                        var name = rest[(slash + 1)..];
                        if (!string.Equals(name, "HEAD", StringComparison.Ordinal))
                        {
                            branches.Add(name);
                        }
                    }
                }
            }
        }

        if (config?.BranchOverrides is { Count: > 0, })
        {
            foreach (var overrideBranch in config.BranchOverrides.Keys)
            {
                if (!string.IsNullOrWhiteSpace(overrideBranch))
                {
                    branches.Add(overrideBranch.Trim());
                }
            }
        }

        var ordered = new List<string>(branches.Count + 1);
        if (!string.IsNullOrWhiteSpace(defaultBranch))
        {
            ordered.Add(defaultBranch);
            branches.Remove(defaultBranch);
        }

        ordered.AddRange(branches.OrderBy(item => item, StringComparer.Ordinal));
        return ordered;
    }

    public async Task<ProjectSetupConfiguration> DetectProjectSetupAsync(string checkout, string revision,
        CancellationToken cancellationToken)
    {
        var target = string.IsNullOrWhiteSpace(revision) ? "HEAD" : revision;
        if (target != "HEAD" && !ShaPattern().IsMatch(target))
        {
            target = "HEAD";
        }

        var resolved = await RunAsync(checkout, ["rev-parse", "--verify", target + "^{commit}",], cancellationToken)
            .ConfigureAwait(false);
        if (resolved is null)
        {
            return ProjectSetupConfiguration.Empty;
        }

        var blobs = await ReadTreeBlobsAsync(checkout, resolved.Trim(), cancellationToken).ConfigureAwait(false);
        if (blobs is null)
        {
            return ProjectSetupConfiguration.Empty;
        }

        var allPaths = blobs.Keys.OrderBy(path => path, StringComparer.Ordinal).ToArray();
        return ProjectContextMapBuilder.DetectDefaults(allPaths);
    }

    public async Task<IReadOnlyDictionary<string, string>> ReadProjectContextFilesAsync(string checkout, string revision,
        IReadOnlyList<string> paths, int maxTotalBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!ShaPattern().IsMatch(revision) || maxTotalBytes <= 0)
        {
            return result;
        }

        var remaining = maxTotalBytes;
        foreach (var path in paths.Distinct(StringComparer.Ordinal))
        {
            if (!GitIgnoreMatcher.IsSafeRelativePath(path))
            {
                continue;
            }

            var text = await RunAsync(checkout, ["cat-file", "blob", revision + ":" + path,], cancellationToken)
                .ConfigureAwait(false);
            if (text?.Contains('\0', StringComparison.Ordinal) != false)
            {
                continue;
            }

            var bytes = System.Text.Encoding.UTF8.GetByteCount(text);
            if (bytes > remaining)
            {
                continue;
            }

            remaining -= bytes;
            result[path] = text;
        }

        return result;
    }

    private static async Task<Dictionary<string, string>?> ReadTreeBlobsAsync(string checkout, string revision,
        CancellationToken cancellationToken)
    {
        var treeOutput = await RunAsync(checkout, ["ls-tree", "-r", "--full-tree", "-z", revision,], cancellationToken)
            .ConfigureAwait(false);
        if (treeOutput is null)
        {
            return null;
        }

        var blobs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in treeOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = entry.IndexOf('\t', StringComparison.Ordinal);
            if (tab <= 0)
            {
                continue;
            }

            var header = entry[..tab].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (header.Length != 3 || header[1] != "blob" || header[0] is not ("100644" or "100755")
                || !ShaPattern().IsMatch(header[2]))
            {
                continue;
            }

            blobs[entry[(tab + 1)..]] = header[2];
        }

        return blobs;
    }

    private static async Task<Dictionary<string, (string? Title, bool IsBinary, bool IsOversized)>> ReadBlobMetadataAsync(
        string checkout, string revision, HashSet<string> previewPaths, Dictionary<string, string> blobs,
        CancellationToken cancellationToken)
    {
        const long maxFileBytes = 512_000;
        var metadata = new Dictionary<string, (string? Title, bool IsBinary, bool IsOversized)>(StringComparer.Ordinal);
        if (previewPaths.Count == 0)
        {
            return metadata;
        }

        var ordered = previewPaths.OrderBy(path => path, StringComparer.Ordinal).ToArray();
        var batchInput = string.Join('\n', ordered.Select(path => blobs[path])) + "\n";
        var sizeOutput = await RunWithInputAsync(checkout, ["cat-file", "--batch-check=%(objecttype) %(objectsize)",],
            batchInput, cancellationToken).ConfigureAwait(false);
        var sizeLines = sizeOutput?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < ordered.Length; i++)
        {
            var path = ordered[i];
            var oversized = false;
            if (sizeLines is not null && i < sizeLines.Length)
            {
                var parts = sizeLines[i].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2 && long.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var size)
                    && size > maxFileBytes)
                {
                    oversized = true;
                }
            }

            if (oversized)
            {
                metadata[path] = (null, false, true);
                continue;
            }

            if (!ProjectContextMapBuilder.IsMarkdownPath(path))
            {
                metadata[path] = (null, false, false);
                continue;
            }

            var text = await RunAsync(checkout, ["cat-file", "blob", revision + ":" + path,], cancellationToken)
                .ConfigureAwait(false);
            if (text is null)
            {
                metadata[path] = (null, false, false);
                continue;
            }

            var isBinary = text.Contains('\0', StringComparison.Ordinal);
            var title = isBinary ? null : ProjectContextMapBuilder.ExtractSummary(path, text);
            metadata[path] = (title, isBinary, false);
        }

        return metadata;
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

    private static GitCheckout? TryInspectFast(string relative, string path)
    {
        var gitDir = new DirectoryInfo(Path.Combine(path, ".git"));
        if (!gitDir.Exists || gitDir.LinkTarget is not null)
        {
            return null;
        }

        var headFile = new FileInfo(Path.Combine(gitDir.FullName, "HEAD"));
        var configFile = new FileInfo(Path.Combine(gitDir.FullName, "config"));
        if (!headFile.Exists || headFile.LinkTarget is not null
            || !configFile.Exists || configFile.LinkTarget is not null
            || !HasValidHead(headFile.FullName))
        {
            return null;
        }

        var section = "";
        string? currentRemote = null;
        var remoteOrder = new List<string>();
        var remoteUrls = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var rawLine in File.ReadLines(configFile.FullName))
        {
            var trimmed = rawLine.Trim();
            if (trimmed.Length == 0 || trimmed[0] is '#' or ';')
            {
                continue;
            }

            if (trimmed[0] == '[')
            {
                if (trimmed[^1] != ']')
                {
                    return null;
                }

                var header = trimmed[1..^1].Trim();
                if (header.StartsWith("include", StringComparison.OrdinalIgnoreCase)
                    || header.StartsWith("url ", StringComparison.OrdinalIgnoreCase)
                    || header.StartsWith("url\"", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                var remoteMatch = RemoteSectionPattern().Match(header);
                if (remoteMatch.Success)
                {
                    var name = remoteMatch.Groups[1].Value;
                    if (name.Contains('\\', StringComparison.Ordinal) || name.Contains('"', StringComparison.Ordinal))
                    {
                        return null;
                    }

                    section = "remote";
                    currentRemote = name;
                    if (!remoteUrls.ContainsKey(name))
                    {
                        remoteOrder.Add(name);
                        remoteUrls[name] = [];
                    }
                }
                else if (string.Equals(header, "core", StringComparison.OrdinalIgnoreCase))
                {
                    section = "core";
                    currentRemote = null;
                }
                else
                {
                    section = "";
                    currentRemote = null;
                }

                continue;
            }

            var equals = trimmed.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                continue;
            }

            var key = trimmed[..equals].Trim();
            var value = trimmed[(equals + 1)..].Trim();
            if (section == "core")
            {
                if (string.Equals(key, "bare", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                if (string.Equals(key, "worktree", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
            }
            else if (section == "remote" && currentRemote is not null
                && string.Equals(key, "url", StringComparison.OrdinalIgnoreCase))
            {
                if (value.Contains('#', StringComparison.Ordinal)
                    || value.Contains(';', StringComparison.Ordinal)
                    || value.Contains('"', StringComparison.Ordinal)
                    || value.Contains('\\', StringComparison.Ordinal))
                {
                    return null;
                }

                remoteUrls[currentRemote].Add(value);
            }
        }

        var remotes = new List<GitRemote>(remoteOrder.Count);
        foreach (var name in remoteOrder)
        {
            var urls = remoteUrls[name];
            if (urls.Count != 1)
            {
                return null;
            }

            if (ReadRemote(name, urls[0]) is { } remote)
            {
                remotes.Add(remote);
            }
        }

        return new(relative, remotes, HasOtherRemotes: remoteOrder.Count != remotes.Count);
    }

    private static bool HasValidHead(string headPath)
    {
        foreach (var line in File.ReadLines(headPath))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            return trimmed.StartsWith("ref: ", StringComparison.Ordinal) || ShaPattern().IsMatch(trimmed);
        }

        return false;
    }

    [GeneratedRegex(@"\Aremote\s+""([^""]+)""\z", RegexOptions.CultureInvariant)]
    private static partial Regex RemoteSectionPattern();

    public static string? GitHubFullName(string remote)
    {
        ArgumentNullException.ThrowIfNull(remote);
        var match = GitHubRemotePattern().Match(remote);
        return match.Success ? match.Groups[1].Value : null;
    }

    [GeneratedRegex(@"\A(?:https://github\.com/|ssh://git@github\.com/|git@github\.com:)([A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+?)(?:\.git)?/?\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GitHubRemotePattern();

    [GeneratedRegex(@"\A[0-9a-fA-F]{40}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ShaPattern();

    private static Task<string?> RunAsync(string checkout, IReadOnlyList<string> arguments, in CancellationToken cancellationToken)
    {
        return RunWithInputAsync(checkout, arguments, null, cancellationToken);
    }

    private static async Task<string?> RunWithInputAsync(string checkout, IReadOnlyList<string> arguments, string? stdin,
        CancellationToken cancellationToken, IReadOnlyDictionary<string, string>? environment = null)
    {
        if (!Directory.Exists(checkout))
        {
            return null;
        }

        var utf8NoBom = new System.Text.UTF8Encoding(false);
        var start = new ProcessStartInfo("git")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = stdin is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = utf8NoBom,
            StandardErrorEncoding = utf8NoBom,
        };
        if (stdin is not null)
        {
            start.StandardInputEncoding = utf8NoBom;
        }

        foreach (var key in start.Environment.Keys.Where(key => key.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            start.Environment.Remove(key);
        }

        if (environment is not null)
        {
            foreach (var setting in environment)
            {
                start.Environment[setting.Key] = setting.Value;
            }
        }

        if (arguments[0] is "cat-file" or "ls-tree")
        {
            start.ArgumentList.Add("--no-replace-objects");
            start.ArgumentList.Add("--no-lazy-fetch");
        }

        foreach (var argument in new[] { "--literal-pathspecs", "-C", checkout, })
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        await _processConcurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Git could not be started.");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(_defaultGitTimeout);
            try
            {
                if (stdin is not null)
                {
                    await process.StandardInput.WriteAsync(stdin.AsMemory(), deadline.Token).ConfigureAwait(false);
                    process.StandardInput.Close();
                }

                var stdout = process.StandardOutput.ReadToEndAsync(deadline.Token);
                var stderr = process.StandardError.ReadToEndAsync(deadline.Token);
                await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
                await stderr.ConfigureAwait(false);
                var result = await stdout.ConfigureAwait(false);
                return process.ExitCode == 0 ? result.Replace("\r\n", "\n", StringComparison.Ordinal) : null;
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                }

                cancellationToken.ThrowIfCancellationRequested();
                return null;
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new InvalidOperationException("Git is unavailable. Install a Git version that supports local-only object inspection.");
        }
        finally
        {
            _processConcurrency.Release();
        }
    }
}