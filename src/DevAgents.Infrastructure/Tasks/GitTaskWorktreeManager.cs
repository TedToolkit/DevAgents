// -----------------------------------------------------------------------
// <copyright file="GitTaskWorktreeManager.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;

using DevAgents.Agents.Planning;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Workspaces;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Tasks;

[Singleton<ITaskWorktreeManager>]
public sealed partial class GitTaskWorktreeManager : ITaskWorktreeManager
{
    private static readonly string[] _documentationExtensions = [".md", ".markdown", ".txt", ".rst",];

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _repoWorktreeGates = new(
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    public async Task<TaskWorktreeHandle> EnsureWorktreeAsync(
        string checkout, int taskId, string branchName, string targetBranch, string targetRevision, bool readOnly,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);
        ArgumentException.ThrowIfNullOrWhiteSpace(branchName);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetRevision);

        var fullCheckout = Path.GetFullPath(checkout);
        await ProjectStoragePaths.InitializeAsync(fullCheckout, cancellationToken).ConfigureAwait(false);
        var worktreesRoot = ProjectStoragePaths.SubdirectoryFor(fullCheckout, "worktrees");
        Directory.CreateDirectory(worktreesRoot);

        var folderName = TaskBranchNamer.ToWorktreeFolderName(branchName);
        var worktreePath = Path.Combine(worktreesRoot, folderName);
        var resolvedBase = await ResolveRevisionAsync(fullCheckout, targetRevision, targetBranch, cancellationToken)
            .ConfigureAwait(false);

        if (Directory.Exists(worktreePath))
        {
            var probe = await RunGitAsync(worktreePath, ["rev-parse", "--is-inside-work-tree",], cancellationToken)
                .ConfigureAwait(false);
            if (probe.ExitCode == 0 && probe.Stdout.Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                var head = await RunGitAsync(worktreePath, ["rev-parse", "HEAD",], cancellationToken).ConfigureAwait(false);
                var currentBase = head.ExitCode == 0 && !string.IsNullOrWhiteSpace(head.Stdout)
                    ? head.Stdout.Trim()
                    : resolvedBase;
                return new(fullCheckout, worktreePath, branchName, currentBase, Reused: true);
            }
        }

        var repoGate = _repoWorktreeGates.GetOrAdd(fullCheckout, static _ => new(1, 1));
        await repoGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var pruned = false;
            if (Directory.Exists(worktreePath))
            {
                var probe = await RunGitAsync(worktreePath, ["rev-parse", "--is-inside-work-tree",], cancellationToken)
                    .ConfigureAwait(false);
                if (probe.ExitCode == 0 && probe.Stdout.Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
                {
                    var head = await RunGitAsync(worktreePath, ["rev-parse", "HEAD",], cancellationToken).ConfigureAwait(false);
                    var currentBase = head.ExitCode == 0 && !string.IsNullOrWhiteSpace(head.Stdout)
                        ? head.Stdout.Trim()
                        : resolvedBase;
                    return new(fullCheckout, worktreePath, branchName, currentBase, Reused: true);
                }

                _ = await RunGitAsync(fullCheckout, ["worktree", "remove", "--force", "--", worktreePath,], cancellationToken)
                    .ConfigureAwait(false);
                if (Directory.Exists(worktreePath))
                {
                    Directory.Delete(worktreePath, recursive: true);
                }

                _ = await RunGitAsync(fullCheckout, ["worktree", "prune",], cancellationToken).ConfigureAwait(false);
                pruned = true;
            }

            var hooks = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
            string[] addArgs = readOnly
                ? [
                    "--no-replace-objects", "--no-lazy-fetch", "-c", $"core.hooksPath={hooks}",
                    "worktree", "add", "--detach", "--", worktreePath, resolvedBase,
                  ]
                : [
                    "--no-replace-objects", "--no-lazy-fetch", "-c", $"core.hooksPath={hooks}",
                    "worktree", "add", "-B", branchName, "--", worktreePath, resolvedBase,
                  ];
            var addResult = await RunGitAsync(fullCheckout, addArgs, cancellationToken).ConfigureAwait(false);
            if (addResult.ExitCode != 0 && !pruned)
            {
                _ = await RunGitAsync(fullCheckout, ["worktree", "prune",], cancellationToken).ConfigureAwait(false);
                addResult = await RunGitAsync(fullCheckout, addArgs, cancellationToken).ConfigureAwait(false);
            }

            if (addResult.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Could not allocate isolated worktree for Task &{taskId}: {addResult.Stderr.Trim()}");
            }

            return new(fullCheckout, worktreePath, branchName, resolvedBase, Reused: false);
        }
        finally
        {
            repoGate.Release();
        }
    }

    public async Task<string> CreateInitialCommitIfNeededAsync(
        string worktreePath, string baseCommitSha, string message, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        var head = await RunGitAsync(worktreePath, ["rev-parse", "HEAD",], cancellationToken).ConfigureAwait(false);
        var currentSha = head.Stdout.Trim();
        if (!string.IsNullOrWhiteSpace(baseCommitSha)
            && !string.Equals(currentSha, baseCommitSha, StringComparison.OrdinalIgnoreCase))
        {
            return currentSha;
        }

        var commit = await RunGitAsync(
            worktreePath, ["commit", "--allow-empty", "-m", message, "--no-verify",], cancellationToken).ConfigureAwait(false);
        if (commit.ExitCode != 0)
        {
            throw new InvalidOperationException($"Could not create initial draft commit: {commit.Stderr.Trim()}");
        }

        var nextHead = await RunGitAsync(worktreePath, ["rev-parse", "HEAD",], cancellationToken).ConfigureAwait(false);
        return nextHead.Stdout.Trim();
    }

    public async Task PushBranchAsync(
        string worktreePath, string branchName, string candidateSha, string? token, RepositoryPlatform platform,
        CancellationToken cancellationToken, bool forceWithLease = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(branchName);

        var args = new List<string>();
        AddAuthExtraHeader(args, token, platform);
        args.Add("push");
        if (forceWithLease)
        {
            args.Add("--force-with-lease");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(candidateSha);
        args.AddRange(["-u", "origin", $"{candidateSha}:refs/heads/{branchName}",]);
        var push = await RunGitAsync(worktreePath, args, cancellationToken).ConfigureAwait(false);
        if (push.ExitCode == 0)
        {
            return;
        }

        throw new InvalidOperationException($"Git push failed for `{branchName}`: {push.Stderr.Trim()}");
    }

    public async Task<TaskWipSnapshot> ExportWipPatchAndResetAsync(
        string worktreePath, string patchPath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(patchPath);

        if (!Directory.Exists(worktreePath))
        {
            return new(false, null, null);
        }

        var status = await RunGitAsync(worktreePath, ["status", "--porcelain=v1", "-uall",], cancellationToken)
            .ConfigureAwait(false);
        if (status.ExitCode != 0 || string.IsNullOrWhiteSpace(status.Stdout))
        {
            return new(false, null, null);
        }

        _ = await RunGitAsync(worktreePath, ["add", "-N", "--", ".",], cancellationToken).ConfigureAwait(false);
        var diff = await RunGitAsync(worktreePath, ["diff", "HEAD",], cancellationToken).ConfigureAwait(false);
        var stat = await RunGitAsync(worktreePath, ["diff", "--stat", "HEAD",], cancellationToken).ConfigureAwait(false);

        string? savedPatchPath = null;
        if (diff.ExitCode == 0 && !string.IsNullOrWhiteSpace(diff.Stdout))
        {
            var dir = Path.GetDirectoryName(patchPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            await File.WriteAllTextAsync(patchPath, diff.Stdout, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            savedPatchPath = patchPath;
        }

        _ = await RunGitAsync(worktreePath, ["reset", "--hard", "HEAD",], cancellationToken).ConfigureAwait(false);
        _ = await RunGitAsync(worktreePath, ["clean", "-fd",], cancellationToken).ConfigureAwait(false);

        var summary = string.IsNullOrWhiteSpace(stat.Stdout) ? null : stat.Stdout.Trim();
        return new(savedPatchPath is not null, savedPatchPath, summary);
    }

    public async Task<TaskCheckpointCommitResult> CommitCheckpointAsync(
        string worktreePath, string message, IReadOnlyList<string>? allowedPaths, bool documentationOnly,
        CancellationToken cancellationToken, TaskGitCommitIdentity? identity = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        var changedFiles = await ListWorkingTreeChangesAsync(worktreePath, cancellationToken).ConfigureAwait(false);
        if (changedFiles.Count == 0)
        {
            var head = await RunGitAsync(worktreePath, ["rev-parse", "HEAD",], cancellationToken).ConfigureAwait(false);
            return new(false, head.Stdout.Trim(), [], null);
        }

        var violation = await ValidateFrameAsync(worktreePath, changedFiles, allowedPaths, documentationOnly, cancellationToken)
            .ConfigureAwait(false);
        if (violation is not null)
        {
            return new(true, "", changedFiles, violation);
        }

        var add = await RunGitAsync(worktreePath, ["add", "-A",], cancellationToken).ConfigureAwait(false);
        if (add.ExitCode != 0)
        {
            throw new InvalidOperationException($"Failed to stage checkpoint changes: {add.Stderr.Trim()}");
        }

        var commit = await RunGitAsync(worktreePath, ["commit", "-m", message, "--no-verify",], cancellationToken, identity)
            .ConfigureAwait(false);
        if (commit.ExitCode != 0)
        {
            throw new InvalidOperationException($"Failed to commit checkpoint: {commit.Stderr.Trim()}");
        }

        var sha = await RunGitAsync(worktreePath, ["rev-parse", "HEAD",], cancellationToken).ConfigureAwait(false);
        return new(true, sha.Stdout.Trim(), changedFiles, null);
    }

    public async Task<string> GetDiffStatAsync(
        string worktreePath, string baseCommitSha, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(worktreePath) || string.IsNullOrWhiteSpace(baseCommitSha))
        {
            return "";
        }

        var stat = await RunGitAsync(worktreePath, ["diff", "--stat", $"{baseCommitSha}..HEAD",], cancellationToken)
            .ConfigureAwait(false);
        return stat.ExitCode == 0 ? stat.Stdout.Trim() : "";
    }

    public async Task<string> GetDiffAsync(
        string worktreePath, string baseCommitSha, int maxChars, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(worktreePath) || string.IsNullOrWhiteSpace(baseCommitSha) || maxChars <= 0)
        {
            return "";
        }

        var diff = await RunGitAsync(worktreePath, ["diff", $"{baseCommitSha}..HEAD",], cancellationToken)
            .ConfigureAwait(false);
        if (diff.ExitCode != 0 || string.IsNullOrWhiteSpace(diff.Stdout))
        {
            return "";
        }

        return diff.Stdout.Length > maxChars ? diff.Stdout[..maxChars] + "\n... (diff truncated)" : diff.Stdout;
    }

    public async Task RemoveWorktreeAsync(
        string checkout, int taskId, string? branchName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(checkout))
        {
            return;
        }

        var fullCheckout = Path.GetFullPath(checkout);
        var repoGate = _repoWorktreeGates.GetOrAdd(fullCheckout, static _ => new(1, 1));
        await repoGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var root = ProjectStoragePaths.SubdirectoryFor(fullCheckout, "worktrees");
            var candidates = new List<string>();
            candidates.Add(Path.Combine(root, $"task-{taskId}"));
            if (!string.IsNullOrWhiteSpace(branchName))
            {
                candidates.Insert(0, Path.Combine(root, TaskBranchNamer.ToWorktreeFolderName(branchName)));
            }

            foreach (var worktreePath in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(worktreePath))
                {
                    continue;
                }

                _ = await RunGitAsync(fullCheckout, ["worktree", "remove", "--force", "--", worktreePath,], cancellationToken)
                    .ConfigureAwait(false);
                if (!Directory.Exists(worktreePath))
                {
                    continue;
                }

                try
                {
                    Directory.Delete(worktreePath, recursive: true);
                }
                catch (IOException)
                {
                    // Best-effort cleanup if OS holds a transient directory handle.
                }
            }

            _ = await RunGitAsync(fullCheckout, ["worktree", "prune",], cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            repoGate.Release();
        }
    }

    private static async Task<string?> ValidateFrameAsync(
        string worktreePath,
        IReadOnlyList<string> changedFiles,
        IReadOnlyList<string>? allowedPaths,
        bool documentationOnly,
        CancellationToken cancellationToken)
    {
        var normalizedAllowed = allowedPaths
            ?.Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(NormalizeRelativePath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in changedFiles)
        {
            var path = NormalizeRelativePath(raw);
            if (path.StartsWith(".devagents/", StringComparison.OrdinalIgnoreCase)
                || path.Equals(".devagents", StringComparison.OrdinalIgnoreCase))
            {
                return $"Frame violation: managed directory `.devagents/` cannot be committed (`{path}`).";
            }

            if (documentationOnly && !_documentationExtensions.Any(ext => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
            {
                return $"Frame violation: documentation stage modified non-documentation file `{path}`.";
            }

            if (normalizedAllowed is { Count: > 0, } && !normalizedAllowed.Contains(path))
            {
                return $"Frame violation: file `{path}` is outside the planned target files.";
            }

            var fullPath = Path.Combine(worktreePath, path);
            if (File.Exists(fullPath) && await ContainsConflictMarkersAsync(fullPath, cancellationToken).ConfigureAwait(false))
            {
                return $"Frame violation: unresolved Git conflict markers remain in `{path}`.";
            }
        }

        return null;
    }

    private static async Task<bool> ContainsConflictMarkersAsync(string filePath, CancellationToken cancellationToken)
    {
        try
        {
            var lines = await File.ReadAllLinesAsync(filePath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            var hasStart = false;
            var hasMiddle = false;
            var hasEnd = false;
            foreach (var line in lines)
            {
                if (line.StartsWith("<<<<<<< ", StringComparison.Ordinal))
                {
                    hasStart = true;
                }
                else if (hasStart && line.Equals("=======", StringComparison.Ordinal))
                {
                    hasMiddle = true;
                }
                else if (hasStart && hasMiddle && line.StartsWith(">>>>>>> ", StringComparison.Ordinal))
                {
                    hasEnd = true;
                    break;
                }
            }

            return hasStart && hasMiddle && hasEnd;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static string NormalizeRelativePath(string path)
    {
        return path.Replace('\\', '/').Trim().TrimStart('.', '/');
    }

    private static async Task<IReadOnlyList<string>> ListWorkingTreeChangesAsync(
        string worktreePath, CancellationToken cancellationToken)
    {
        var status = await RunGitAsync(worktreePath, ["status", "--porcelain=v1", "-z", "-uall",], cancellationToken)
            .ConfigureAwait(false);
        if (status.ExitCode != 0 || string.IsNullOrEmpty(status.Stdout))
        {
            return [];
        }

        var entries = status.Stdout.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var paths = new List<string>(entries.Length);
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            if (entry.Length < 4)
            {
                continue;
            }

            var code = entry[..2];
            var path = entry[3..];
            if (code.Contains('R', StringComparison.Ordinal) || code.Contains('C', StringComparison.Ordinal))
            {
                if (i + 1 < entries.Length)
                {
                    path = entries[++i];
                }
            }

            paths.Add(NormalizeRelativePath(path));
        }

        return paths.Distinct(StringComparer.Ordinal).ToArray();
    }

    public async Task<string> ReadCleanTreeAsync(string worktreePath, string candidateSha, CancellationToken cancellationToken)
    {
        var status = await RunGitAsync(worktreePath, ["status", "--porcelain",], cancellationToken).ConfigureAwait(false);
        var head = await RunGitAsync(worktreePath, ["log", "-1", "--format=%H:%T",], cancellationToken).ConfigureAwait(false);
        var identity = head.Stdout.Trim().Split(':');
        if (status.ExitCode != 0 || status.Stdout.Length != 0 || head.ExitCode != 0 || identity.Length != 2
            || string.IsNullOrWhiteSpace(candidateSha) || !string.Equals(identity[0], candidateSha, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The reviewed worktree has changed. Verify it again before delivery.");
        }

        return identity[1];
    }

    public async Task<string> ResolveHeadShaAsync(
        string worktreePath, string fallback, CancellationToken cancellationToken)
    {
        try
        {
            var result = await RunGitAsync(worktreePath, ["rev-parse", "HEAD",], cancellationToken).ConfigureAwait(false);
            return result.ExitCode == 0 && !string.IsNullOrWhiteSpace(result.Stdout)
                ? result.Stdout.Trim()
                : fallback;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            return fallback;
        }
    }

    private static async Task<string> ResolveRevisionAsync(
        string checkout, string targetRevision, string targetBranch, CancellationToken cancellationToken)
    {
        var direct = await RunGitAsync(checkout, ["rev-parse", "--verify", $"{targetRevision}^{{commit}}",], cancellationToken)
            .ConfigureAwait(false);
        if (direct.ExitCode == 0 && !string.IsNullOrWhiteSpace(direct.Stdout))
        {
            return direct.Stdout.Trim();
        }

        if (!string.IsNullOrWhiteSpace(targetBranch))
        {
            var byBranch = await RunGitAsync(checkout, ["rev-parse", "--verify", $"{targetBranch}^{{commit}}",], cancellationToken)
                .ConfigureAwait(false);
            if (byBranch.ExitCode == 0 && !string.IsNullOrWhiteSpace(byBranch.Stdout))
            {
                return byBranch.Stdout.Trim();
            }
        }

        var head = await RunGitAsync(checkout, ["rev-parse", "--verify", "HEAD^{commit}",], cancellationToken)
            .ConfigureAwait(false);
        if (head.ExitCode == 0 && !string.IsNullOrWhiteSpace(head.Stdout))
        {
            return head.Stdout.Trim();
        }

        throw new InvalidOperationException($"Target revision `{targetRevision}` could not be resolved in `{checkout}`.");
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunGitAsync(
        string workingDirectory, IReadOnlyList<string> args, CancellationToken cancellationToken,
        TaskGitCommitIdentity? identity = null)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
        startInfo.Environment["GIT_AUTHOR_NAME"] = identity?.AuthorName ?? "DevAgents";
        startInfo.Environment["GIT_AUTHOR_EMAIL"] = identity?.AuthorEmail ?? "devagents@local";
        startInfo.Environment["GIT_COMMITTER_NAME"] = identity?.CommitterName ?? "DevAgents";
        startInfo.Environment["GIT_COMMITTER_EMAIL"] = identity?.CommitterEmail ?? "devagents@local";

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start git process.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }

            throw;
        }

        return (process.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false));
    }
}