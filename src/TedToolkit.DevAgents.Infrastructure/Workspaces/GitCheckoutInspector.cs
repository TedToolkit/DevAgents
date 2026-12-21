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

        var names = await RunAsync(path, ["remote",], cancellationToken).ConfigureAwait(false);
        var remotes = new List<GitRemote>();
        foreach (var name in (names ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var urls = await RunAsync(path, ["remote", "get-url", "--all", "--", name,], cancellationToken).ConfigureAwait(false);
            var list = urls?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (list is { Length: 1, } && GitHubFullName(list[0]) is { } fullName)
            {
                remotes.Add(new(name, fullName));
            }
        }

        return new(relative, remotes);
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