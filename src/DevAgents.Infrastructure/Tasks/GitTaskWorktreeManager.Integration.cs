// -----------------------------------------------------------------------
// <copyright file="GitTaskWorktreeManager.Integration.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;

namespace DevAgents.Infrastructure.Tasks;

public sealed partial class GitTaskWorktreeManager
{
    private const int MAX_INTEGRATION_DIFF_CHARS = 16_000;

    public async Task<string> FetchTargetBranchHeadAsync(
        string checkout, string targetBranch, string? token, RepositoryPlatform platform,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetBranch);

        var fullCheckout = Path.GetFullPath(checkout);
        if (await HasOriginRemoteAsync(fullCheckout, cancellationToken).ConfigureAwait(false))
        {
            var args = new List<string>();
            AddAuthExtraHeader(args, token, platform);
            args.AddRange(["fetch", "origin", $"refs/heads/{targetBranch}:refs/remotes/origin/{targetBranch}",]);
            var fetch = await RunGitAsync(fullCheckout, args, cancellationToken).ConfigureAwait(false);
            if (fetch.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Failed to fetch target branch `{targetBranch}` from origin: {fetch.Stderr.Trim()}");
            }

            var remoteHead = await RunGitAsync(
                fullCheckout, ["rev-parse", "--verify", $"refs/remotes/origin/{targetBranch}^{{commit}}",], cancellationToken)
                .ConfigureAwait(false);
            if (remoteHead.ExitCode == 0 && !string.IsNullOrWhiteSpace(remoteHead.Stdout))
            {
                return remoteHead.Stdout.Trim();
            }
        }

        var localHead = await RunGitAsync(
            fullCheckout, ["rev-parse", "--verify", $"refs/heads/{targetBranch}^{{commit}}",], cancellationToken)
            .ConfigureAwait(false);
        if (localHead.ExitCode == 0 && !string.IsNullOrWhiteSpace(localHead.Stdout))
        {
            return localHead.Stdout.Trim();
        }

        throw new InvalidOperationException($"Could not resolve head commit for target branch `{targetBranch}`.");
    }

    public async Task<TaskCandidateFinalizeResult> FinalizeCandidateAsync(
        string worktreePath, string baseCommitSha, string commitMessage,
        CancellationToken cancellationToken, TaskGitCommitIdentity? identity = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseCommitSha);
        ArgumentException.ThrowIfNullOrWhiteSpace(commitMessage);

        var treeDiff = await RunGitAsync(worktreePath, ["diff", "--quiet", baseCommitSha, "HEAD",], cancellationToken)
            .ConfigureAwait(false);
        if (treeDiff.ExitCode == 0)
        {
            return new(false, baseCommitSha);
        }

        var currentHead = await ResolveHeadShaAsync(worktreePath, baseCommitSha, cancellationToken).ConfigureAwait(false);
        var countResult = await RunGitAsync(
            worktreePath, ["rev-list", "--count", $"{baseCommitSha}..HEAD",], cancellationToken).ConfigureAwait(false);
        var commitCount = countResult.ExitCode == 0
            && int.TryParse(countResult.Stdout.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedCount)
            ? parsedCount
            : 2;

        var subjectResult = await RunGitAsync(worktreePath, ["log", "-1", "--format=%s", "HEAD",], cancellationToken)
            .ConfigureAwait(false);
        var subject = subjectResult.ExitCode == 0 ? subjectResult.Stdout.Trim() : "";

        if (commitCount == 1 && !subject.StartsWith("chore(task-", StringComparison.OrdinalIgnoreCase))
        {
            return new(true, currentHead);
        }

        var reset = await RunGitAsync(worktreePath, ["reset", "--soft", baseCommitSha,], cancellationToken)
            .ConfigureAwait(false);
        if (reset.ExitCode != 0)
        {
            throw new InvalidOperationException($"Failed to squash candidate commits: {reset.Stderr.Trim()}");
        }

        var commit = await RunGitAsync(
            worktreePath, ["commit", "-m", commitMessage, "--no-verify",], cancellationToken, identity)
            .ConfigureAwait(false);
        if (commit.ExitCode != 0)
        {
            throw new InvalidOperationException($"Failed to create finalized candidate commit: {commit.Stderr.Trim()}");
        }

        var newHead = await ResolveHeadShaAsync(worktreePath, currentHead, cancellationToken).ConfigureAwait(false);
        return new(true, newHead);
    }

    public async Task<TaskBranchRebaseResult> TryRebaseOntoTargetAsync(
        string worktreePath, string oldBaseCommitSha, string targetCommitSha,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(oldBaseCommitSha);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetCommitSha);

        var previousHead = await ResolveHeadShaAsync(worktreePath, oldBaseCommitSha, cancellationToken).ConfigureAwait(false);
        if (string.Equals(oldBaseCommitSha, targetCommitSha, StringComparison.OrdinalIgnoreCase))
        {
            return new(true, previousHead, []);
        }

        var upstreamSummary = await CaptureUpstreamSummaryAsync(
            worktreePath, oldBaseCommitSha, targetCommitSha, cancellationToken).ConfigureAwait(false);
        var upstreamDiff = await CaptureRangeDiffAsync(
            worktreePath, oldBaseCommitSha, targetCommitSha, cancellationToken).ConfigureAwait(false);

        var rebase = await RunGitAsync(
            worktreePath, ["rebase", "--onto", targetCommitSha, oldBaseCommitSha, "HEAD",], cancellationToken)
            .ConfigureAwait(false);
        if (rebase.ExitCode == 0)
        {
            var newHead = await ResolveHeadShaAsync(worktreePath, previousHead, cancellationToken).ConfigureAwait(false);
            return new(true, newHead, [], upstreamSummary, upstreamDiff);
        }

        var conflictingFiles = await ListConflictingFilesAsync(worktreePath, cancellationToken).ConfigureAwait(false);
        _ = await RunGitAsync(worktreePath, ["rebase", "--abort",], CancellationToken.None).ConfigureAwait(false);

        var error = string.IsNullOrWhiteSpace(rebase.Stderr) ? rebase.Stdout.Trim() : rebase.Stderr.Trim();
        return new(false, previousHead, conflictingFiles, upstreamSummary, upstreamDiff, error);
    }

    public async Task<TaskConflictWorkspaceResult> PrepareConflictResolutionWorktreeAsync(
        string worktreePath, string oldBaseCommitSha, string candidateCommitSha, string targetCommitSha,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(oldBaseCommitSha);
        ArgumentException.ThrowIfNullOrWhiteSpace(candidateCommitSha);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetCommitSha);

        var upstreamSummary = await CaptureUpstreamSummaryAsync(
            worktreePath, oldBaseCommitSha, targetCommitSha, cancellationToken).ConfigureAwait(false);
        var upstreamDiff = await CaptureRangeDiffAsync(
            worktreePath, oldBaseCommitSha, targetCommitSha, cancellationToken).ConfigureAwait(false);
        var candidateDiff = await CaptureRangeDiffAsync(
            worktreePath, oldBaseCommitSha, candidateCommitSha, cancellationToken).ConfigureAwait(false);

        var reset = await RunGitAsync(worktreePath, ["reset", "--hard", targetCommitSha,], cancellationToken)
            .ConfigureAwait(false);
        if (reset.ExitCode != 0)
        {
            throw new InvalidOperationException($"Failed to advance worktree to target `{targetCommitSha}`: {reset.Stderr.Trim()}");
        }

        _ = await RunGitAsync(worktreePath, ["clean", "-fd",], cancellationToken).ConfigureAwait(false);
        _ = await RunGitAsync(worktreePath, ["cherry-pick", "--no-commit", candidateCommitSha,], cancellationToken)
            .ConfigureAwait(false);

        var conflictingFiles = await ListConflictingFilesAsync(worktreePath, cancellationToken).ConfigureAwait(false);
        _ = await RunGitAsync(worktreePath, ["reset", "--mixed", "HEAD",], cancellationToken).ConfigureAwait(false);
        var cherryPickHead = await RunGitAsync(
            worktreePath, ["rev-parse", "--git-path", "CHERRY_PICK_HEAD",], cancellationToken).ConfigureAwait(false);
        if (cherryPickHead.ExitCode == 0 && !string.IsNullOrWhiteSpace(cherryPickHead.Stdout))
        {
            var headFile = cherryPickHead.Stdout.Trim();
            var fullHeadPath = Path.IsPathRooted(headFile) ? headFile : Path.Combine(worktreePath, headFile);
            if (File.Exists(fullHeadPath))
            {
                File.Delete(fullHeadPath);
            }
        }

        return new(targetCommitSha, upstreamSummary, upstreamDiff, candidateDiff, conflictingFiles);
    }

    public async Task<string> PushDirectToTargetBranchAsync(
        string worktreePath, string checkout, string targetBranch, string? token, RepositoryPlatform platform,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetBranch);

        var fullCheckout = Path.GetFullPath(checkout);
        var headSha = await ResolveHeadShaAsync(worktreePath, "", cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(headSha))
        {
            throw new InvalidOperationException("Cannot push empty HEAD commit to target branch.");
        }

        if (await HasOriginRemoteAsync(fullCheckout, cancellationToken).ConfigureAwait(false))
        {
            var args = new List<string>();
            AddAuthExtraHeader(args, token, platform);
            args.AddRange(["push", "origin", $"HEAD:refs/heads/{targetBranch}",]);
            var push = await RunGitAsync(worktreePath, args, cancellationToken).ConfigureAwait(false);
            if (push.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Direct fast-forward push to `{targetBranch}` failed: {push.Stderr.Trim()}");
            }

            return headSha;
        }

        var ancestorCheck = await RunGitAsync(
            worktreePath, ["merge-base", "--is-ancestor", $"refs/heads/{targetBranch}", "HEAD",], cancellationToken)
            .ConfigureAwait(false);
        if (ancestorCheck.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Cannot fast-forward local target branch `{targetBranch}` from `{headSha}`.");
        }

        var checkedOutBranch = await GetCheckedOutBranchAsync(fullCheckout, cancellationToken).ConfigureAwait(false);
        if (string.Equals(checkedOutBranch, targetBranch, StringComparison.Ordinal))
        {
            var status = await RunGitAsync(fullCheckout, ["status", "--porcelain=v1",], cancellationToken)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(status.Stdout))
            {
                throw new InvalidOperationException(
                    $"Primary checkout has uncommitted changes on `{targetBranch}`; cannot fast-forward locally.");
            }

            var merge = await RunGitAsync(fullCheckout, ["merge", "--ff-only", headSha,], cancellationToken)
                .ConfigureAwait(false);
            if (merge.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Local fast-forward merge into `{targetBranch}` failed: {merge.Stderr.Trim()}");
            }

            return headSha;
        }

        var updateRef = await RunGitAsync(
            fullCheckout, ["update-ref", $"refs/heads/{targetBranch}", headSha,], cancellationToken)
            .ConfigureAwait(false);
        if (updateRef.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Failed to update local branch `{targetBranch}`: {updateRef.Stderr.Trim()}");
        }

        return headSha;
    }

    public async Task DeleteLocalBranchAsync(
        string checkout, string branchName, string? protectedBranch, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(checkout) || string.IsNullOrWhiteSpace(branchName)
            || string.Equals(branchName, protectedBranch, StringComparison.Ordinal))
        {
            return;
        }

        var fullCheckout = Path.GetFullPath(checkout);
        var checkedOut = await GetCheckedOutBranchAsync(fullCheckout, cancellationToken).ConfigureAwait(false);
        if (string.Equals(branchName, checkedOut, StringComparison.Ordinal))
        {
            return;
        }

        _ = await RunGitAsync(fullCheckout, ["branch", "-D", "--", branchName,], cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task DeleteRemoteBranchAsync(
        string checkout, string branchName, string? protectedBranch, string? token, RepositoryPlatform platform,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(checkout) || string.IsNullOrWhiteSpace(branchName)
            || string.Equals(branchName, protectedBranch, StringComparison.Ordinal))
        {
            return;
        }

        var fullCheckout = Path.GetFullPath(checkout);
        if (!await HasOriginRemoteAsync(fullCheckout, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var args = new List<string>();
        AddAuthExtraHeader(args, token, platform);
        args.AddRange(["push", "origin", "--delete", branchName,]);
        _ = await RunGitAsync(fullCheckout, args, cancellationToken).ConfigureAwait(false);
    }

    private static void AddAuthExtraHeader(List<string> args, string? token, RepositoryPlatform platform)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return;
        }

        var user = platform == RepositoryPlatform.GitLab ? "oauth2" : "x-access-token";
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{token}"));
        args.Add("-c");
        args.Add($"http.extraheader=AUTHORIZATION: basic {encoded}");
    }

    private static async Task<bool> HasOriginRemoteAsync(string checkout, CancellationToken cancellationToken)
    {
        var remote = await RunGitAsync(checkout, ["remote", "get-url", "origin",], cancellationToken)
            .ConfigureAwait(false);
        return remote.ExitCode == 0 && !string.IsNullOrWhiteSpace(remote.Stdout);
    }

    private static async Task<string?> GetCheckedOutBranchAsync(string checkout, CancellationToken cancellationToken)
    {
        var result = await RunGitAsync(checkout, ["symbolic-ref", "--quiet", "--short", "HEAD",], cancellationToken)
            .ConfigureAwait(false);
        return result.ExitCode == 0 && !string.IsNullOrWhiteSpace(result.Stdout)
            ? result.Stdout.Trim()
            : null;
    }

    private static async Task<IReadOnlyList<string>> ListConflictingFilesAsync(
        string worktreePath, CancellationToken cancellationToken)
    {
        var result = await RunGitAsync(
            worktreePath, ["diff", "--name-only", "--diff-filter=U",], cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.Stdout))
        {
            return [];
        }

        return result.Stdout
            .Split(['\r', '\n',], StringSplitOptions.RemoveEmptyEntries)
            .Select(NormalizeRelativePath)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static async Task<string?> CaptureUpstreamSummaryAsync(
        string worktreePath, string oldBaseCommitSha, string targetCommitSha, CancellationToken cancellationToken)
    {
        var log = await RunGitAsync(
            worktreePath, ["log", "--oneline", "-n", "20", $"{oldBaseCommitSha}..{targetCommitSha}",], cancellationToken)
            .ConfigureAwait(false);
        return log.ExitCode == 0 && !string.IsNullOrWhiteSpace(log.Stdout) ? log.Stdout.Trim() : null;
    }

    private static async Task<string?> CaptureRangeDiffAsync(
        string worktreePath, string fromSha, string toSha, CancellationToken cancellationToken)
    {
        var diff = await RunGitAsync(
            worktreePath, ["diff", $"{fromSha}..{toSha}",], cancellationToken).ConfigureAwait(false);
        if (diff.ExitCode != 0 || string.IsNullOrWhiteSpace(diff.Stdout))
        {
            return null;
        }

        return diff.Stdout.Length > MAX_INTEGRATION_DIFF_CHARS
            ? diff.Stdout[..MAX_INTEGRATION_DIFF_CHARS] + "\n... (diff truncated)"
            : diff.Stdout;
    }
}