using System.Diagnostics;
using System.Text.RegularExpressions;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Projects;
using TedToolkit.DevAgents.Application.Workspaces;

namespace TedToolkit.DevAgents.Infrastructure.Workspaces;

[Singleton<IGitCheckoutInspector>]
public sealed partial class GitCheckoutInspector : IGitCheckoutInspector
{
    private static readonly string[] _requiredPaths =
    [
        "docs/product/README.md",
        "docs/principles/README.md",
        "docs/architecture/README.md",
        "docs/development/commits.md",
        "docs/development/verification.md",
        "build/verify.ps1",
    ];

    public async Task<IReadOnlyList<GitCheckout>> DiscoverAsync(string root, CancellationToken cancellationToken)
    {
        var checkoutRoot = WorkspacePaths.Resolve(root, ".");
        var directories = new Stack<string>();
        directories.Push(checkoutRoot);
        var discovered = new List<GitCheckout>();
        var options = new EnumerationOptions()
        {
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        while (directories.TryPop(out var directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (HasGitMarker(directory))
            {
                try
                {
                    discovered.Add(await InspectAsync(checkoutRoot, directory, cancellationToken).ConfigureAwait(false));
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    // An invalid or removed checkout does not prevent sibling discovery.
                }

                continue;
            }

            try
            {
                foreach (var child in Directory.EnumerateDirectories(directory, "*", options))
                {
                    directories.Push(child);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A directory may disappear while scanning.
            }
        }

        return discovered.OrderBy(item => item.RelativePath, StringComparer.OrdinalIgnoreCase).ToArray();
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

    public async Task<GitCheckout> InspectAsync(string root, string checkout, CancellationToken cancellationToken)
    {
        var relative = WorkspacePaths.GetRelative(root, checkout);
        var path = WorkspacePaths.Resolve(root, relative);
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
            throw new ArgumentException("Enter a repository HTTPS or Git SSH address without credentials.", nameof(address));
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
            || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)
            || ((uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0) && (uri.Scheme != "ssh" || uri.UserInfo != "git")))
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

        var files = new List<GuidanceFile>();
        foreach (var path in _requiredPaths)
        {
            var entry = await RunAsync(checkout, ["ls-tree", "--full-tree", revision, "--", path,], cancellationToken)
                .ConfigureAwait(false);
            if (entry is null)
            {
                return new(branch, revision, false, []);
            }

            var present = entry.StartsWith("100644 blob ", StringComparison.Ordinal)
                || entry.StartsWith("100755 blob ", StringComparison.Ordinal);
            if (present)
            {
                var objectId = entry.Split(' ', 3)[2].Split('\t')[0];
                if (!ShaPattern().IsMatch(objectId) || await RunAsync(checkout, ["cat-file", "-t", objectId,], cancellationToken)
                    .ConfigureAwait(false) is not "blob\n")
                {
                    return new(branch, revision, false, []);
                }
            }

            files.Add(new(path, present));
        }

        return new(branch, revision, true, files);
    }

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

    private static async Task<string?> RunAsync(string checkout, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(checkout))
        {
            return null;
        }

        var start = new ProcessStartInfo("git")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var key in start.Environment.Keys.Where(key => key.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            start.Environment.Remove(key);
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

        try
        {
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Git could not be started.");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            try
            {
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
    }
}