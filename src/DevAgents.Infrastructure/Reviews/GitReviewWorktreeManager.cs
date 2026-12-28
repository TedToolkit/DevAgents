// -----------------------------------------------------------------------
// <copyright file="GitReviewWorktreeManager.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Reviews;
using DevAgents.Infrastructure.Workspaces;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Reviews;

[Singleton<IReviewWorktreeManager>]
public sealed class GitReviewWorktreeManager : IReviewWorktreeManager
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _repoWorktreeGates = new(
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    public async Task<ReviewWorktreeHandle> EnsureReadOnlyWorktreeAsync(
        string checkout,
        RepositoryPlatform platform,
        int pullRequestNumber,
        string? sourceBranch,
        string? headSha,
        string? baseSha,
        string? token,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);
        var fullCheckout = Path.GetFullPath(checkout);
        if (!Directory.Exists(fullCheckout))
        {
            return FallbackHandle(fullCheckout, headSha, baseSha);
        }

        var insideRepo = await RunGitAsync(fullCheckout, ["rev-parse", "--is-inside-work-tree",], cancellationToken)
            .ConfigureAwait(false);
        if (insideRepo.ExitCode != 0
            || !insideRepo.Stdout.Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            return FallbackHandle(fullCheckout, headSha, baseSha);
        }

        var repoGate = _repoWorktreeGates.GetOrAdd(fullCheckout, static _ => new(1, 1));
        await repoGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await ProjectStoragePaths.InitializeAsync(fullCheckout, cancellationToken).ConfigureAwait(false);
            var worktreesRoot = ProjectStoragePaths.SubdirectoryFor(fullCheckout, "worktrees");
            Directory.CreateDirectory(worktreesRoot);

            var worktreePath = Path.Combine(worktreesRoot, string.Create(CultureInfo.InvariantCulture, $"review-{pullRequestNumber}"));
            var privateRef = BuildPrivateRef(platform, pullRequestNumber);

            var resolvedHead = await ResolveOrFetchHeadCommitAsync(
                fullCheckout, platform, pullRequestNumber, sourceBranch, headSha, baseSha, privateRef, token, cancellationToken)
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(resolvedHead))
            {
                return FallbackHandle(fullCheckout, headSha, baseSha);
            }

            if (Directory.Exists(worktreePath))
            {
                var probe = await RunGitAsync(worktreePath, ["rev-parse", "--is-inside-work-tree",], cancellationToken)
                    .ConfigureAwait(false);
                if (probe.ExitCode == 0 && probe.Stdout.Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
                {
                    var checkoutResult = await RunGitAsync(
                        worktreePath, ["checkout", "--force", "--detach", resolvedHead,], cancellationToken)
                        .ConfigureAwait(false);
                    if (checkoutResult.ExitCode == 0)
                    {
                        _ = await RunGitAsync(worktreePath, ["reset", "--hard", "--quiet", resolvedHead,], cancellationToken)
                            .ConfigureAwait(false);
                        _ = await RunGitAsync(worktreePath, ["clean", "-fd",], cancellationToken).ConfigureAwait(false);
                        return new(fullCheckout, worktreePath, resolvedHead, baseSha, IsIsolatedWorktree: true, Reused: true);
                    }
                }

                await CleanupWorktreeDirectoryAsync(fullCheckout, worktreePath, cancellationToken).ConfigureAwait(false);
            }

            var hooks = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
            string[] addArgs =
            [
                "--no-replace-objects",
                "--no-lazy-fetch",
                "-c",
                $"core.hooksPath={hooks}",
                "worktree",
                "add",
                "--detach",
                "--",
                worktreePath,
                resolvedHead,
            ];
            var addResult = await RunGitAsync(fullCheckout, addArgs, cancellationToken).ConfigureAwait(false);
            if (addResult.ExitCode != 0)
            {
                _ = await RunGitAsync(fullCheckout, ["worktree", "prune",], cancellationToken).ConfigureAwait(false);
                addResult = await RunGitAsync(fullCheckout, addArgs, cancellationToken).ConfigureAwait(false);
            }

            return addResult.ExitCode == 0
                ? new(fullCheckout, worktreePath, resolvedHead, baseSha, IsIsolatedWorktree: true, Reused: false)
                : FallbackHandle(fullCheckout, headSha, baseSha);
        }
        finally
        {
            repoGate.Release();
        }
    }

    public async Task RemoveWorktreeAsync(string checkout, int pullRequestNumber, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(checkout))
        {
            return;
        }

        var fullCheckout = Path.GetFullPath(checkout);
        if (!Directory.Exists(fullCheckout))
        {
            return;
        }

        var repoGate = _repoWorktreeGates.GetOrAdd(fullCheckout, static _ => new(1, 1));
        await repoGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var worktreesRoot = ProjectStoragePaths.SubdirectoryFor(fullCheckout, "worktrees");
            var worktreePath = Path.Combine(worktreesRoot, string.Create(CultureInfo.InvariantCulture, $"review-{pullRequestNumber}"));
            await CleanupWorktreeDirectoryAsync(fullCheckout, worktreePath, cancellationToken).ConfigureAwait(false);

            _ = await RunGitAsync(
                fullCheckout,
                ["update-ref", "-d", BuildPrivateRef(RepositoryPlatform.GitHub, pullRequestNumber),],
                cancellationToken).ConfigureAwait(false);
            _ = await RunGitAsync(
                fullCheckout,
                ["update-ref", "-d", BuildPrivateRef(RepositoryPlatform.GitLab, pullRequestNumber),],
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            repoGate.Release();
        }
    }

    private static async Task<string?> ResolveOrFetchHeadCommitAsync(
        string fullCheckout,
        RepositoryPlatform platform,
        int pullRequestNumber,
        string? sourceBranch,
        string? headSha,
        string? baseSha,
        string privateRef,
        string? token,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(headSha))
        {
            var existing = await TryVerifyCommitAsync(fullCheckout, headSha, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(existing))
            {
                return existing;
            }
        }

        if (!await HasOriginRemoteAsync(fullCheckout, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var platformRef = platform == RepositoryPlatform.GitLab
            ? string.Create(CultureInfo.InvariantCulture, $"refs/merge-requests/{pullRequestNumber}/head")
            : string.Create(CultureInfo.InvariantCulture, $"refs/pull/{pullRequestNumber}/head");

        var fetched = await TryFetchRefAsync(fullCheckout, platform, token, $"+{platformRef}:{privateRef}", cancellationToken)
            .ConfigureAwait(false);
        if (!fetched && !string.IsNullOrWhiteSpace(sourceBranch))
        {
            _ = await TryFetchRefAsync(
                fullCheckout, platform, token, $"+refs/heads/{sourceBranch}:{privateRef}", cancellationToken)
                .ConfigureAwait(false);
        }

        if (!string.IsNullOrWhiteSpace(baseSha)
            && string.IsNullOrWhiteSpace(await TryVerifyCommitAsync(fullCheckout, baseSha, cancellationToken).ConfigureAwait(false)))
        {
            _ = await TryFetchRefAsync(fullCheckout, platform, token, baseSha, cancellationToken).ConfigureAwait(false);
        }

        if (!string.IsNullOrWhiteSpace(headSha))
        {
            var verifiedHead = await TryVerifyCommitAsync(fullCheckout, headSha, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(verifiedHead))
            {
                return verifiedHead;
            }
        }

        return await TryVerifyCommitAsync(fullCheckout, privateRef, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string?> TryVerifyCommitAsync(
        string checkout,
        string revision,
        CancellationToken cancellationToken)
    {
        var result = await RunGitAsync(checkout, ["rev-parse", "--verify", $"{revision}^{{commit}}",], cancellationToken)
            .ConfigureAwait(false);
        return result.ExitCode == 0 && !string.IsNullOrWhiteSpace(result.Stdout)
            ? result.Stdout.Trim()
            : null;
    }

    private static async Task<bool> HasOriginRemoteAsync(string checkout, CancellationToken cancellationToken)
    {
        var remote = await RunGitAsync(checkout, ["remote", "get-url", "origin",], cancellationToken).ConfigureAwait(false);
        return remote.ExitCode == 0 && !string.IsNullOrWhiteSpace(remote.Stdout);
    }

    private static async Task<bool> TryFetchRefAsync(
        string checkout,
        RepositoryPlatform platform,
        string? token,
        string refSpec,
        CancellationToken cancellationToken)
    {
        var args = new List<string>();
        AddAuthExtraHeader(args, token, platform);
        args.AddRange(["fetch", "--no-tags", "origin", refSpec,]);
        var fetch = await RunGitAsync(checkout, args, cancellationToken).ConfigureAwait(false);
        return fetch.ExitCode == 0;
    }

    private static void AddAuthExtraHeader(List<string> args, string? token, RepositoryPlatform platform)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return;
        }

        var headerValue = platform == RepositoryPlatform.GitLab
            ? "Bearer " + token
            : "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"x-access-token:{token}"));
        args.Add("-c");
        args.Add($"http.extraheader=Authorization: {headerValue}");
    }

    private static async Task CleanupWorktreeDirectoryAsync(
        string fullCheckout,
        string worktreePath,
        CancellationToken cancellationToken)
    {
        if (Directory.Exists(worktreePath))
        {
            _ = await RunGitAsync(fullCheckout, ["worktree", "remove", "--force", "--", worktreePath,], cancellationToken)
                .ConfigureAwait(false);
            if (Directory.Exists(worktreePath))
            {
                try
                {
                    Directory.Delete(worktreePath, recursive: true);
                }
                catch (IOException)
                {
                    // Best-effort cleanup if OS holds a transient directory handle.
                }
            }
        }

        _ = await RunGitAsync(fullCheckout, ["worktree", "prune",], cancellationToken).ConfigureAwait(false);
    }

    private static string BuildPrivateRef(RepositoryPlatform platform, int pullRequestNumber)
    {
        var prefix = platform == RepositoryPlatform.GitLab ? "mr" : "pr";
        return string.Create(CultureInfo.InvariantCulture, $"refs/devagents/reviews/{prefix}-{pullRequestNumber}");
    }

    private static ReviewWorktreeHandle FallbackHandle(string fullCheckout, string? headSha, string? baseSha)
    {
        return new(fullCheckout, fullCheckout, headSha ?? "", baseSha, IsIsolatedWorktree: false, Reused: false);
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunGitAsync(
        string workingDirectory,
        IReadOnlyList<string> args,
        CancellationToken cancellationToken)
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