// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryDiffTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Infrastructure.Tasks;
using DevAgents.Infrastructure.Workspaces;

namespace DevAgents.Tests;

internal sealed class TaskDeliveryDiffTests
{
    [Test]
    public async Task ReadsLazyGitDiffSummaryTruncatesLargeDiffsAndFallsBackToPatchAsync()
    {
        using var fixture = new WorkspaceFixture();
        await File.WriteAllTextAsync(Path.Combine(fixture.Checkout, "README.md"), "# Test\n").ConfigureAwait(false);
        _ = await RunGitAsync(fixture.Checkout, ["init",]).ConfigureAwait(false);
        _ = await RunGitAsync(fixture.Checkout, ["config", "user.name", "Test",]).ConfigureAwait(false);
        _ = await RunGitAsync(fixture.Checkout, ["config", "user.email", "test@example.com",]).ConfigureAwait(false);
        _ = await RunGitAsync(fixture.Checkout, ["add", "README.md",]).ConfigureAwait(false);
        _ = await RunGitAsync(fixture.Checkout, ["commit", "-m", "chore: initial",]).ConfigureAwait(false);
        var baseSha = await RunGitAsync(fixture.Checkout, ["rev-parse", "HEAD",]).ConfigureAwait(false);
        await Assert.That(baseSha).IsNotEmpty();

        await File.WriteAllTextAsync(Path.Combine(fixture.Checkout, "small.txt"), "line1\nline2\n").ConfigureAwait(false);
        var bigLines = Enumerable.Range(1, 950).Select(i => $"line {i}");
        await File.WriteAllLinesAsync(Path.Combine(fixture.Checkout, "big.txt"), bigLines).ConfigureAwait(false);

        _ = await RunGitAsync(fixture.Checkout, ["add", "small.txt", "big.txt",]).ConfigureAwait(false);
        _ = await RunGitAsync(fixture.Checkout, ["commit", "-m", "feat: add sample files",]).ConfigureAwait(false);
        var headSha = await RunGitAsync(fixture.Checkout, ["rev-parse", "HEAD",]).ConfigureAwait(false);
        await Assert.That(headSha).IsNotEqualTo(baseSha);

        var delivery = new TaskDeliveryRecord(
            "feat/sample",
            fixture.Checkout,
            TaskDeliveryMode.DirectCommit,
            LastCommitSha: headSha,
            BaseCommitSha: baseSha);
        var reader = new GitTaskDeliveryDiffReader();

        var summary = await reader.ReadSummaryAsync(fixture.Checkout, delivery, taskId: 42, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(summary.IsAvailable).IsTrue();
        await Assert.That(summary.Source).IsEqualTo("Git");
        await Assert.That(summary.Files.Count).IsEqualTo(2);

        var truncated = await reader.ReadFileDiffAsync(
            fixture.Checkout, delivery, taskId: 42, "big.txt", loadFull: false, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(truncated.IsTruncated).IsTrue();
        await Assert.That(truncated.TotalLines).IsGreaterThan(800);

        var full = await reader.ReadFileDiffAsync(
            fixture.Checkout, delivery, taskId: 42, "big.txt", loadFull: true, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(full.IsTruncated).IsFalse();
        await Assert.That(full.UnifiedDiff).Contains("line 950");

        // Fallback to diff.patch when commit SHAs are unreachable locally
        var patchPath = ProjectStoragePaths.TaskDeliveryPatchFile(fixture.Checkout, 42);
        Directory.CreateDirectory(Path.GetDirectoryName(patchPath)!);
        await File.WriteAllTextAsync(patchPath, """
            diff --git a/patch.cs b/patch.cs
            new file mode 100644
            --- /dev/null
            +++ b/patch.cs
            @@ -0,0 +1,2 @@
            +line A
            +line B
            """).ConfigureAwait(false);

        var unreachable = delivery with
        {
            BaseCommitSha = "0000000000000000000000000000000000000000",
            LastCommitSha = "1111111111111111111111111111111111111111",
        };
        var fallbackSummary = await reader.ReadSummaryAsync(fixture.Checkout, unreachable, taskId: 42, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(fallbackSummary.IsAvailable).IsTrue();
        await Assert.That(fallbackSummary.Source).IsEqualTo("PatchFallback");
        await Assert.That(fallbackSummary.Files.Single().Path).IsEqualTo("patch.cs");

        var fallbackFile = await reader.ReadFileDiffAsync(
            fixture.Checkout, unreachable, taskId: 42, "patch.cs", loadFull: false, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(fallbackFile.UnifiedDiff).Contains("+line A");

        var unavailable = await reader.ReadSummaryAsync(fixture.Checkout, unreachable, taskId: 999, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(unavailable.IsAvailable).IsFalse();
        await Assert.That(unavailable.Source).IsEqualTo("Unavailable");
    }

    [Test]
    public async Task FallsBackToWorktreePathWhenCommitObjectsOnlyExistInWorktreeAsync()
    {
        using var fixture = new WorkspaceFixture();
        var wt = Path.Combine(fixture.Checkout, ".devagents", "worktrees", "wt-isolated");
        Directory.CreateDirectory(wt);
        await File.WriteAllTextAsync(Path.Combine(wt, "init.txt"), "base\n").ConfigureAwait(false);
        _ = await RunGitAsync(wt, ["init",]).ConfigureAwait(false);
        _ = await RunGitAsync(wt, ["config", "user.name", "Test",]).ConfigureAwait(false);
        _ = await RunGitAsync(wt, ["config", "user.email", "test@example.com",]).ConfigureAwait(false);
        _ = await RunGitAsync(wt, ["add", "init.txt",]).ConfigureAwait(false);
        _ = await RunGitAsync(wt, ["commit", "-m", "init",]).ConfigureAwait(false);
        var baseSha = await RunGitAsync(wt, ["rev-parse", "HEAD",]).ConfigureAwait(false);

        await File.WriteAllTextAsync(Path.Combine(wt, "feature.cs"), "Console.WriteLine(1);\n").ConfigureAwait(false);
        _ = await RunGitAsync(wt, ["add", "feature.cs",]).ConfigureAwait(false);
        _ = await RunGitAsync(wt, ["commit", "-m", "feat: add feature",]).ConfigureAwait(false);
        var headSha = await RunGitAsync(wt, ["rev-parse", "HEAD",]).ConfigureAwait(false);

        var delivery = new TaskDeliveryRecord(
            "feat/isolated",
            wt,
            TaskDeliveryMode.PullRequest,
            LastCommitSha: headSha,
            BaseCommitSha: baseSha);
        var reader = new GitTaskDeliveryDiffReader();
        var summary = await reader.ReadSummaryAsync(fixture.Checkout, delivery, taskId: 77, CancellationToken.None)
            .ConfigureAwait(false);

        await Assert.That(summary.IsAvailable).IsTrue();
        await Assert.That(summary.Source).IsEqualTo("Git");
        await Assert.That(summary.Files.Single().Path).IsEqualTo("feature.cs");
    }

    private static async Task<string> RunGitAsync(string dir, string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = dir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi)!;
        var stdout = await proc.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        var stderr = await proc.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await proc.WaitForExitAsync().ConfigureAwait(false);
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed ({proc.ExitCode}): {stderr}");
        }

        return stdout.Trim();
    }
}