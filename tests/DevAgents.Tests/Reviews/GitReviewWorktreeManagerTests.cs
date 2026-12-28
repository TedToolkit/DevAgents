// -----------------------------------------------------------------------
// <copyright file="GitReviewWorktreeManagerTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Infrastructure.Reviews;

namespace DevAgents.Tests;

internal sealed class GitReviewWorktreeManagerTests
{
    [Test]
    public async Task EnsureAndRemoveReadOnlyPullRequestWorktreeAsync()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"devagents-review-wt-{Guid.NewGuid():N}");
        var remoteDir = Path.Combine(tempRoot, "remote.git");
        var authorDir = Path.Combine(tempRoot, "author");
        var localDir = Path.Combine(tempRoot, "local");
        Directory.CreateDirectory(tempRoot);

        try
        {
            await RunGitAsync(tempRoot, ["init", "--bare", remoteDir,]).ConfigureAwait(false);
            await RunGitAsync(tempRoot, ["clone", remoteDir, authorDir,]).ConfigureAwait(false);
            await RunGitAsync(authorDir, ["config", "user.name", "Test",]).ConfigureAwait(false);
            await RunGitAsync(authorDir, ["config", "user.email", "test@example.com",]).ConfigureAwait(false);

            await File.WriteAllTextAsync(Path.Combine(authorDir, "README.md"), "base\n").ConfigureAwait(false);
            await RunGitAsync(authorDir, ["add", ".",]).ConfigureAwait(false);
            await RunGitAsync(authorDir, ["commit", "-m", "init",]).ConfigureAwait(false);
            await RunGitAsync(authorDir, ["branch", "-M", "main",]).ConfigureAwait(false);
            await RunGitAsync(authorDir, ["push", "-u", "origin", "main",]).ConfigureAwait(false);
            var baseSha = (await RunGitAsync(authorDir, ["rev-parse", "HEAD",]).ConfigureAwait(false)).Trim();

            await RunGitAsync(tempRoot, ["clone", remoteDir, localDir,]).ConfigureAwait(false);

            // Push PR branch and publish refs/pull/42/head on bare remote
            await RunGitAsync(authorDir, ["checkout", "-b", "feat/pr42",]).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(authorDir, "pr.txt"), "pr-v1\n").ConfigureAwait(false);
            await RunGitAsync(authorDir, ["add", ".",]).ConfigureAwait(false);
            await RunGitAsync(authorDir, ["commit", "-m", "pr commit 1",]).ConfigureAwait(false);
            var prHead1 = (await RunGitAsync(authorDir, ["rev-parse", "HEAD",]).ConfigureAwait(false)).Trim();
            await RunGitAsync(authorDir, ["push", "origin", "HEAD:refs/pull/42/head",]).ConfigureAwait(false);

            // Paused tasks created before task-specific folder names can still own review-42.
            var paused = Path.Combine(localDir, ".devagents", "worktrees", "review-42");
            await RunGitAsync(localDir, ["worktree", "add", "-b", "review/42", paused, baseSha,]).ConfigureAwait(false);
            var original = Path.Combine(paused, "README.md");
            await File.WriteAllTextAsync(original, "staged").ConfigureAwait(false);
            await RunGitAsync(paused, ["add", "README.md",]).ConfigureAwait(false);
            await File.WriteAllTextAsync(original, "unstaged").ConfigureAwait(false);

            var manager = new GitReviewWorktreeManager();
            var handle1 = await manager.EnsureReadOnlyWorktreeAsync(
                localDir, RepositoryPlatform.GitHub, 42, "feat/pr42", prHead1, baseSha, token: null, CancellationToken.None)
                .ConfigureAwait(false);

            await Assert.That(handle1.IsIsolatedWorktree).IsTrue();
            await Assert.That(handle1.HeadSha).IsEqualTo(prHead1);
            await Assert.That(await File.ReadAllTextAsync(original).ConfigureAwait(false)).IsEqualTo("unstaged");
            await Assert.That(File.Exists(Path.Combine(handle1.WorktreePath, "pr.txt"))).IsTrue();

            // Main checkout remains untouched on baseSha
            await Assert.That(File.Exists(Path.Combine(localDir, "pr.txt"))).IsFalse();

            // Push a new commit to PR #42 and reuse worktree
            await File.WriteAllTextAsync(Path.Combine(authorDir, "pr.txt"), "pr-v2\n").ConfigureAwait(false);
            await RunGitAsync(authorDir, ["add", ".",]).ConfigureAwait(false);
            await RunGitAsync(authorDir, ["commit", "-m", "pr commit 2",]).ConfigureAwait(false);
            var prHead2 = (await RunGitAsync(authorDir, ["rev-parse", "HEAD",]).ConfigureAwait(false)).Trim();
            await RunGitAsync(authorDir, ["push", "origin", "HEAD:refs/pull/42/head",]).ConfigureAwait(false);

            var handle2 = await manager.EnsureReadOnlyWorktreeAsync(
                localDir, RepositoryPlatform.GitHub, 42, "feat/pr42", prHead2, baseSha, token: null, CancellationToken.None)
                .ConfigureAwait(false);

            await Assert.That(handle2.IsIsolatedWorktree).IsTrue();
            await Assert.That(handle2.Reused).IsTrue();
            await Assert.That(handle2.HeadSha).IsEqualTo(prHead2);
            var content = await File.ReadAllTextAsync(Path.Combine(handle2.WorktreePath, "pr.txt")).ConfigureAwait(false);
            await Assert.That(content).Contains("pr-v2");

            await manager.RemoveWorktreeAsync(localDir, 42, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(Directory.Exists(handle2.WorktreePath)).IsFalse();
            await Assert.That(await File.ReadAllTextAsync(original).ConfigureAwait(false)).IsEqualTo("unstaged");
            await Assert.That(await RunGitAsync(paused, ["show", ":README.md",]).ConfigureAwait(false)).IsEqualTo("staged");
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best-effort temp cleanup for read-only git object files on Windows.
            }
        }
    }

    private static async Task<string> RunGitAsync(string workingDir, string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("git failed to start");
        var stdout = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        var stderr = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await process.WaitForExitAsync().ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr}");
        }

        return stdout;
    }
}