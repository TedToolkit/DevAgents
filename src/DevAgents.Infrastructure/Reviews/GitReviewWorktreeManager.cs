// -----------------------------------------------------------------------
// <copyright file="GitReviewWorktreeManager.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Globalization;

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
        if (!Directory.Exists(fullCheckout)
            || !await GitWorktreeUtilities.IsInsideWorkTreeAsync(fullCheckout, cancellationToken).ConfigureAwait(false))
        {
            return FallbackHandle(fullCheckout, headSha, baseSha);
        }

        var repoGate = _repoWorktreeGates.GetOrAdd(fullCheckout, static _ => new(1, 1));
        await repoGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await ProjectStoragePaths.InitializeAsync(fullCheckout, cancellationToken).ConfigureAwait(false);
            var worktreePath = GetReviewWorktreePath(fullCheckout, pullRequestNumber);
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
                if (await GitWorktreeUtilities.IsInsideWorkTreeAsync(worktreePath, cancellationToken).ConfigureAwait(false))
                {
                    var checkoutResult = await GitWorktreeUtilities.RunGitAsync(
                        worktreePath, ["checkout", "--force", "--detach", resolvedHead,], cancellationToken)
                        .ConfigureAwait(false);
                    if (checkoutResult.ExitCode == 0)
                    {
                        _ = await GitWorktreeUtilities.RunGitAsync(
                            worktreePath, ["reset", "--hard", "--quiet", resolvedHead,], cancellationToken).ConfigureAwait(false);
                        _ = await GitWorktreeUtilities.RunGitAsync(worktreePath, ["clean", "-fd",], cancellationToken)
                            .ConfigureAwait(false);
                        return new(fullCheckout, worktreePath, resolvedHead, baseSha, IsIsolatedWorktree: true, Reused: true);
                    }
                }

                await GitWorktreeUtilities.CleanupWorktreeDirectoryAsync(fullCheckout, worktreePath, cancellationToken)
                    .ConfigureAwait(false);
            }

            string[] addArgs =
            [
                "--no-replace-objects",
                "--no-lazy-fetch",
                "-c",
                $"core.hooksPath={GitWorktreeUtilities.GetNullHooksPath()}",
                "worktree",
                "add",
                "--detach",
                "--",
                worktreePath,
                resolvedHead,
            ];
            var addResult = await GitWorktreeUtilities.RunGitAsync(fullCheckout, addArgs, cancellationToken).ConfigureAwait(false);
            if (addResult.ExitCode != 0)
            {
                _ = await GitWorktreeUtilities.RunGitAsync(fullCheckout, ["worktree", "prune",], cancellationToken)
                    .ConfigureAwait(false);
                addResult = await GitWorktreeUtilities.RunGitAsync(fullCheckout, addArgs, cancellationToken).ConfigureAwait(false);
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
            var worktreePath = GetReviewWorktreePath(fullCheckout, pullRequestNumber);
            await GitWorktreeUtilities.CleanupWorktreeDirectoryAsync(fullCheckout, worktreePath, cancellationToken)
                .ConfigureAwait(false);

            _ = await GitWorktreeUtilities.RunGitAsync(
                fullCheckout,
                ["update-ref", "-d", BuildPrivateRef(RepositoryPlatform.GitHub, pullRequestNumber),],
                cancellationToken).ConfigureAwait(false);
            _ = await GitWorktreeUtilities.RunGitAsync(
                fullCheckout,
                ["update-ref", "-d", BuildPrivateRef(RepositoryPlatform.GitLab, pullRequestNumber),],
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            repoGate.Release();
        }
    }

    private static string GetReviewWorktreePath(string checkout, int pullRequestNumber)
    {
        // Legacy task branches such as review/42 can own worktrees/review-42, including its paused index.
        var root = ProjectStoragePaths.SubdirectoryFor(checkout, "review-worktrees");
        var path = Path.Combine(root, string.Create(CultureInfo.InvariantCulture, $"review-{pullRequestNumber}"));
        ProjectStoragePaths.RequireOrdinaryDirectory(path);
        return path;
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
            var existing = await GitWorktreeUtilities.TryVerifyCommitAsync(fullCheckout, headSha, cancellationToken)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(existing))
            {
                return existing;
            }
        }

        if (!await GitWorktreeUtilities.HasOriginRemoteAsync(fullCheckout, cancellationToken).ConfigureAwait(false))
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
            && string.IsNullOrWhiteSpace(
                await GitWorktreeUtilities.TryVerifyCommitAsync(fullCheckout, baseSha, cancellationToken).ConfigureAwait(false)))
        {
            _ = await TryFetchRefAsync(fullCheckout, platform, token, baseSha, cancellationToken).ConfigureAwait(false);
        }

        if (!string.IsNullOrWhiteSpace(headSha))
        {
            var verifiedHead = await GitWorktreeUtilities.TryVerifyCommitAsync(fullCheckout, headSha, cancellationToken)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(verifiedHead))
            {
                return verifiedHead;
            }
        }

        return await GitWorktreeUtilities.TryVerifyCommitAsync(fullCheckout, privateRef, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> TryFetchRefAsync(
        string checkout,
        RepositoryPlatform platform,
        string? token,
        string refSpec,
        CancellationToken cancellationToken)
    {
        var args = new List<string>();
        GitWorktreeUtilities.AddAuthExtraHeader(args, token, platform);
        args.AddRange(["fetch", "--no-tags", "origin", refSpec,]);
        var fetch = await GitWorktreeUtilities.RunGitAsync(checkout, args, cancellationToken).ConfigureAwait(false);
        return fetch.ExitCode == 0;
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
}