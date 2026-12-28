// -----------------------------------------------------------------------
// <copyright file="PerformanceAndConcurrencyTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Infrastructure.Persistence;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests;

internal sealed class PerformanceAndConcurrencyTests
{
    [Test]
    public async Task DefaultMaxConcurrentTasksIsFourAsync()
    {
        var preference = new RuntimePreference();
        await Assert.That(preference.EffectiveMaxConcurrentTasks).IsEqualTo(4);
    }

    [Test]
    public async Task FileLockSerializesConcurrentInProcessAcquisitionsWithoutPollingFailuresAsync()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"devagents-filelock-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var lockPath = Path.Combine(directory, "shared.lock");
        try
        {
            var activeHolders = 0;
            var maxObservedHolders = 0;
            var completed = 0;

            await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
            {
                var stream = await FileLock.AcquireAsync(
                    lockPath,
                    TimeSpan.FromSeconds(5),
                    TimeSpan.FromMilliseconds(100),
                    CancellationToken.None).ConfigureAwait(false);
                await using var lifetime = stream.ConfigureAwait(false);
                var current = Interlocked.Increment(ref activeHolders);
                if (current > maxObservedHolders)
                {
                    Interlocked.Exchange(ref maxObservedHolders, current);
                }

                await Task.Delay(5).ConfigureAwait(false);
                Interlocked.Decrement(ref activeHolders);
                Interlocked.Increment(ref completed);
            })).ConfigureAwait(false);

            await Assert.That(completed).IsEqualTo(8);
            await Assert.That(maxObservedHolders).IsEqualTo(1);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task GitTaskWorktreeManagerAllocatesConcurrentWorktreesSafelyAsync()
    {
        var repo = Path.Combine(Path.GetTempPath(), $"devagents-wt-perf-{Guid.NewGuid():N}");
        Directory.CreateDirectory(repo);
        try
        {
            await RunGitAsync(repo, ["init", "-b", "main",]).ConfigureAwait(false);
            await RunGitAsync(repo, ["config", "user.name", "DevAgents Test",]).ConfigureAwait(false);
            await RunGitAsync(repo, ["config", "user.email", "test@devagents.local",]).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(repo, "README.md"), "# test\n").ConfigureAwait(false);
            await RunGitAsync(repo, ["add", "README.md",]).ConfigureAwait(false);
            await RunGitAsync(repo, ["commit", "-m", "init",]).ConfigureAwait(false);

            var manager = new GitTaskWorktreeManager();
            var handles = await Task.WhenAll(Enumerable.Range(1, 3).Select(taskId =>
                manager.EnsureWorktreeAsync(
                    repo,
                    taskId,
                    $"feat/task-{taskId}",
                    "main",
                    "main",
                    readOnly: false,
                    CancellationToken.None))).ConfigureAwait(false);

            await Assert.That(handles.Length).IsEqualTo(3);
            foreach (var handle in handles)
            {
                await Assert.That(Directory.Exists(handle.WorktreePath)).IsTrue();
                await Assert.That(handle.Reused).IsFalse();
            }

            await Task.WhenAll(handles.Select((handle, idx) =>
                manager.RemoveWorktreeAsync(repo, idx + 1, handle.BranchName, CancellationToken.None))).ConfigureAwait(false);

            foreach (var handle in handles)
            {
                await Assert.That(Directory.Exists(handle.WorktreePath)).IsFalse();
            }
        }
        finally
        {
            try
            {
                Directory.Delete(repo, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static async Task RunGitAsync(string directory, string[] args)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start git.");
        await process.WaitForExitAsync().ConfigureAwait(false);
        if (process.ExitCode == 0)
        {
            return;
        }

        var err = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
        throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {err}");
    }
}