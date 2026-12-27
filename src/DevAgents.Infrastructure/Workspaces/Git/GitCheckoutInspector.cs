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

    private readonly record struct UntrackedStorageEntry(
        bool IndexExists,
        long IndexLength,
        long IndexWriteUtcTicks,
        long HeadWriteUtcTicks);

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

        var remoteOutput = await RunAsync(path, ["remote", "-v",], cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("Git could not list the checkout's remotes.");
        var allRemoteNames = new HashSet<string>(StringComparer.Ordinal);
        var fetchUrlsByRemote = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var line in remoteOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var tabIndex = line.IndexOf('\t', StringComparison.Ordinal);
            if (tabIndex <= 0)
            {
                continue;
            }

            var name = line[..tabIndex].Trim();
            var rest = line[(tabIndex + 1)..].Trim();
            allRemoteNames.Add(name);
            if (!rest.EndsWith(" (fetch)", StringComparison.Ordinal))
            {
                continue;
            }

            var url = rest[..^" (fetch)".Length].Trim();
            if (!fetchUrlsByRemote.TryGetValue(name, out var urls))
            {
                urls = new(StringComparer.Ordinal);
                fetchUrlsByRemote[name] = urls;
            }

            urls.Add(url);
        }

        var remotes = new List<GitRemote>();
        foreach (var name in allRemoteNames)
        {
            if (fetchUrlsByRemote.TryGetValue(name, out var urls) && urls.Count == 1
                && ReadRemote(name, urls.Single()) is { } remote)
            {
                remotes.Add(remote);
            }
        }

        return new(relative, remotes, HasOtherRemotes: allRemoteNames.Count != remotes.Count);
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