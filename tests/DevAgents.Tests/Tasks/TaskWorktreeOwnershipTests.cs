// -----------------------------------------------------------------------
// <copyright file="TaskWorktreeOwnershipTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Application.Workspaces;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests;

internal sealed class TaskWorktreeOwnershipTests
{
    [Test]
    public async Task ConcurrentCollisionsReopenOnlyTheirOwnBranchAsync()
    {
        using var repo = new Repository();
        var initial = await repo.InitializeAsync().ConfigureAwait(false);
        var results = await Task.WhenAll(
            repo.EnsureAsync(1, "feature/a-b"),
            repo.EnsureAsync(2, "feature-a/b"),
            repo.EnsureAsync(1, "feature/a-b")).ConfigureAwait(false);

        await Assert.That(results[0].WorktreePath).IsNotEqualTo(results[1].WorktreePath);
        await Assert.That(results[0].WorktreePath).IsEqualTo(results[2].WorktreePath);
        await Assert.That(results.Count(handle => handle.Reused)).IsEqualTo(1);
        for (var id = 1; id <= 2; id++)
        {
            var branch = id == 1 ? "feature/a-b" : "feature-a/b";
            var handle = await repo.EnsureAsync(id, branch).ConfigureAwait(false);
            await Assert.That(handle.WorktreePath).IsEqualTo(results[id - 1].WorktreePath);
            await AssertRootAsync(handle, branch, initial).ConfigureAwait(false);
        }
    }

    [Test]
    public async Task ResumePreservesOriginalBaseAfterBothBranchesAdvanceAsync()
    {
        using var repo = new Repository();
        var initial = await repo.InitializeAsync().ConfigureAwait(false);
        var path = (await repo.EnsureAsync().ConfigureAwait(false)).WorktreePath;
        await Assert.That(await GitAsync(path, "status", "--porcelain").ConfigureAwait(false)).IsEqualTo("");
        await GitAsync(path, "commit", "--allow-empty", "-m", "progress").ConfigureAwait(false);
        var tip = await GitAsync(path, "rev-parse", "HEAD").ConfigureAwait(false);
        await GitAsync(repo.Root, "commit", "--allow-empty", "-m", "upstream").ConfigureAwait(false);
        var sentinel = await WriteSentinelAsync(path).ConfigureAwait(false);

        var reopened = await new GitTaskWorktreeManager().EnsureWorktreeAsync(
            repo.Root, 1, "feature/test", "main", "main", false, CancellationToken.None).ConfigureAwait(false);

        await AssertRootAsync(reopened, "feature/test", initial).ConfigureAwait(false);
        await Assert.That(reopened.WorktreePath).IsEqualTo(path);
        await Assert.That(await GitAsync(path, "rev-parse", "HEAD").ConfigureAwait(false)).IsEqualTo(tip);
        await AssertSentinelAsync(sentinel).ConfigureAwait(false);
    }

    [Test]
    [Arguments("ordinary")]
    [Arguments("copied-pointer")]
    [Arguments("foreign")]
    [Arguments("foreign-linked")]
    [Arguments("wrong-branch")]
    [Arguments("broken")]
    [Arguments("replacement")]
    public async Task RejectsSubstitutedOccupantWithoutChangingFilesOrRefsAsync(string kind)
    {
        using var repo = new Repository();
        await repo.InitializeAsync().ConfigureAwait(false);
        var path = (await repo.EnsureAsync().ConfigureAwait(false)).WorktreePath;
        await GitAsync(path, "commit", "--allow-empty", "-m", "progress").ConfigureAwait(false);
        if (kind == "wrong-branch")
        {
            await GitAsync(path, "switch", "-c", "unexpected").ConfigureAwait(false);
        }
        else if (kind == "replacement")
        {
            await GitAsync(repo.Root, "worktree", "remove", path).ConfigureAwait(false);
            await GitAsync(repo.Root, "worktree", "add", path, "feature/test").ConfigureAwait(false);
        }
        else
        {
            Directory.Move(path, Path.Combine(repo.Root, "saved"));
            Directory.CreateDirectory(path);
            if (kind == "copied-pointer")
            {
                File.Copy(Path.Combine(repo.Root, "saved", ".git"), Path.Combine(path, ".git"));
            }
            else if (kind == "foreign")
            {
                await GitAsync(path, "init", "-b", "feature/test").ConfigureAwait(false);
                await GitAsync(path, "commit", "--allow-empty", "-m", "foreign").ConfigureAwait(false);
            }
            else if (kind == "foreign-linked")
            {
                var foreignRoot = Directory.CreateDirectory(Path.Combine(repo.Root, "other")).FullName;
                await GitAsync(foreignRoot, "init", "-b", "main").ConfigureAwait(false);
                await GitAsync(foreignRoot, "commit", "--allow-empty", "-m", "other").ConfigureAwait(false);
                await GitAsync(foreignRoot, "worktree", "add", "-b", "feature/test", path).ConfigureAwait(false);
            }
            else if (kind == "broken")
            {
                await File.WriteAllTextAsync(Path.Combine(path, ".git"), "gitdir: missing").ConfigureAwait(false);
            }
        }

        var sentinel = await WriteSentinelAsync(path).ConfigureAwait(false);
        var refs = await GitAsync(repo.Root, "show-ref").ConfigureAwait(false);
        var foreign = kind is "foreign" or "foreign-linked" ? await GitAsync(path, "show-ref").ConfigureAwait(false) : null;
        await Assert.That(() => repo.EnsureAsync()).Throws<InvalidOperationException>();
        if (kind == "copied-pointer")
        {
            await Assert.That(() => repo.Manager.RemoveWorktreeAsync(repo.Root, 1, "feature/test", CancellationToken.None))
                .Throws<InvalidOperationException>();
        }

        await AssertSentinelAsync(sentinel).ConfigureAwait(false);
        await Assert.That(await GitAsync(repo.Root, "show-ref").ConfigureAwait(false)).IsEqualTo(refs);
        if (foreign is null)
        {
            return;
        }

        await Assert.That(await GitAsync(path, "show-ref").ConfigureAwait(false)).IsEqualTo(foreign);
    }

    [Test]
    public async Task AnotherTaskCannotAdoptOrRemoveOwnedBranchAsync()
    {
        using var repo = new Repository();
        await repo.InitializeAsync().ConfigureAwait(false);
        var handle = await repo.EnsureAsync().ConfigureAwait(false);
        var sentinel = await WriteSentinelAsync(handle.WorktreePath).ConfigureAwait(false);
        await Assert.That(() => repo.EnsureAsync(2)).Throws<InvalidOperationException>();
        var branch = await repo.Manager.RemoveWorktreeAsync(repo.Root, 2, handle.BranchName, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(branch).IsNull();
        await AssertSentinelAsync(sentinel).ConfigureAwait(false);
    }

    [Test]
    public async Task ExistingUnregisteredBranchIsNeverResetAsync()
    {
        using var repo = new Repository();
        await repo.InitializeAsync().ConfigureAwait(false);
        await GitAsync(repo.Root, "branch", "feature/test").ConfigureAwait(false);
        await GitAsync(repo.Root, "commit", "--allow-empty", "-m", "later").ConfigureAwait(false);
        var before = await GitAsync(repo.Root, "show-ref").ConfigureAwait(false);
        await Assert.That(() => repo.EnsureAsync()).Throws<InvalidOperationException>();
        var removed = await repo.Manager.RemoveWorktreeAsync(repo.Root, 1, "feature/test", CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(removed).IsNull();
        await Assert.That(await GitAsync(repo.Root, "show-ref").ConfigureAwait(false)).IsEqualTo(before);
    }

    [Test]
    public async Task InvestigationRequiresDetachedHeadAtPinnedCommitAsync()
    {
        using var repo = new Repository();
        var initial = await repo.InitializeAsync().ConfigureAwait(false);
        var handle = await repo.EnsureAsync(readOnly: true, revision: initial).ConfigureAwait(false);
        await GitAsync(repo.Root, "commit", "--allow-empty", "-m", "later").ConfigureAwait(false);
        var reopened = await repo.EnsureAsync(readOnly: true, revision: initial).ConfigureAwait(false);
        await AssertRootAsync(reopened, "", initial).ConfigureAwait(false);
        await Assert.That(reopened.WorktreePath).IsEqualTo(handle.WorktreePath);
        await Assert.That(() => repo.EnsureAsync()).Throws<InvalidOperationException>();
        await GitAsync(handle.WorktreePath, "switch", "--detach", "main").ConfigureAwait(false);
        await Assert.That(() => repo.EnsureAsync(readOnly: true, revision: initial)).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task LegacyRegistrationNeedsMatchingDeliveryEvidenceAsync()
    {
        using var repo = new Repository();
        var initial = await repo.InitializeAsync().ConfigureAwait(false);
        var path = Path.Combine(repo.Root, ".devagents", "worktrees", "feature-test");
        await GitAsync(repo.Root, "worktree", "add", "-b", "feature/test", path).ConfigureAwait(false);
        await GitAsync(path, "commit", "--allow-empty", "-m", "local").ConfigureAwait(false);
        var sentinel = await WriteSentinelAsync(path).ConfigureAwait(false);
        await Assert.That(() => repo.EnsureAsync()).Throws<InvalidOperationException>();

        var delivery = new TaskDeliveryRecord("feature/test", path, TaskDeliveryMode.PullRequest, BaseCommitSha: initial);
        var handle = await repo.Manager.EnsureWorktreeAsync(repo.Root, 1, delivery.BranchName, "main", "main",
            false, CancellationToken.None, delivery).ConfigureAwait(false);
        await AssertRootAsync(handle, delivery.BranchName, initial).ConfigureAwait(false);
        await Assert.That(WorkspacePaths.SamePath(handle.WorktreePath, path)).IsTrue();
        await Assert.That(() => repo.Manager.EnsureWorktreeAsync(repo.Root, 2, delivery.BranchName, "main", "main",
            false, CancellationToken.None, delivery)).Throws<InvalidOperationException>();
        await AssertSentinelAsync(sentinel).ConfigureAwait(false);
        await GitAsync(repo.Root, "worktree", "remove", "--force", path).ConfigureAwait(false);
        await GitAsync(repo.Root, "worktree", "add", path, delivery.BranchName).ConfigureAwait(false);
        var replacement = await WriteSentinelAsync(path).ConfigureAwait(false);
        await Assert.That(() => repo.Manager.EnsureWorktreeAsync(repo.Root, 1, delivery.BranchName, "main", "main",
            false, CancellationToken.None, delivery)).Throws<InvalidOperationException>();
        await AssertSentinelAsync(replacement).ConfigureAwait(false);
    }

    [Test]
    public async Task MissingInvestigationPinDoesNotFallBackToAnotherRevisionAsync()
    {
        using var repo = new Repository();
        await repo.InitializeAsync().ConfigureAwait(false);
        await Assert.That(() => repo.EnsureAsync(readOnly: true, revision: new string('a', 40)))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task CopiedGitPointerDoesNotProveRegistrationAsync()
    {
        using var repo = new Repository();
        await repo.InitializeAsync().ConfigureAwait(false);
        var path = (await repo.EnsureAsync().ConfigureAwait(false)).WorktreePath;
        var moved = Path.Combine(repo.Root, "moved");
        await GitAsync(repo.Root, "worktree", "move", path, moved).ConfigureAwait(false);
        Directory.CreateDirectory(path);
        File.Copy(Path.Combine(moved, ".git"), Path.Combine(path, ".git"));
        var sentinel = await WriteSentinelAsync(path).ConfigureAwait(false);
        await Assert.That(() => repo.EnsureAsync()).Throws<InvalidOperationException>();
        await AssertSentinelAsync(sentinel).ConfigureAwait(false);
    }

    [Test]
    public async Task RebasedWriterStaysAttachedAndUsesUpdatedDeliveryBaseAsync()
    {
        using var repo = new Repository();
        var initial = await repo.InitializeAsync().ConfigureAwait(false);
        var worktree = await repo.EnsureAsync().ConfigureAwait(false);
        await GitAsync(worktree.WorktreePath, "commit", "--allow-empty", "-m", "progress").ConfigureAwait(false);
        await GitAsync(repo.Root, "commit", "--allow-empty", "-m", "upstream").ConfigureAwait(false);
        var target = await GitAsync(repo.Root, "rev-parse", "main").ConfigureAwait(false);
        var result = await repo.Manager.TryRebaseOntoTargetAsync(
            worktree.WorktreePath, initial, target, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.Succeeded).IsTrue();

        var delivery = new TaskDeliveryRecord(
            worktree.BranchName, worktree.WorktreePath, TaskDeliveryMode.DirectCommit, BaseCommitSha: target);
        var reopened = await repo.Manager.EnsureWorktreeAsync(
            repo.Root, 1, worktree.BranchName, "main", initial, false, CancellationToken.None, delivery).ConfigureAwait(false);
        await AssertRootAsync(reopened, worktree.BranchName, target).ConfigureAwait(false);
    }

    [Test]
    public async Task ResumeKeepsDisambiguatedBranchWhenCompetitorLeavesAsync()
    {
        using var repo = new Repository();
        var initial = await repo.InitializeAsync().ConfigureAwait(false);
        const string requested = "docs/shared";
        var definition = new TaskDefinition(
            1, "Documentation", "Title", "Objective", "Context", ["docs/a.md",], ["Constraint",],
            [new TaskCriterion("c1", "Outcome", "Proof", TaskCriterionKind.Outcome),],
            "main", initial, [], [], "Deliverable", WorktreeBranch: requested);
        var competitor = new PreparedTask(1, [definition,], WorktreeBranch: requested);
        var assigned = TaskWorkflowDeliveryExecutor.EnsureExclusiveBranchName(requested, 2, [competitor,]);
        var handle = await repo.EnsureAsync(2, assigned).ConfigureAwait(false);
        await GitAsync(handle.WorktreePath, "commit", "--allow-empty", "-m", "progress").ConfigureAwait(false);
        var delivery = new TaskDeliveryRecord(assigned, handle.WorktreePath, TaskDeliveryMode.PullRequest, BaseCommitSha: initial);
        var task = new PreparedTask(2, [definition,], WorktreeBranch: requested, Delivery: delivery);
        var candidate = TaskWorkflowDeliveryExecutor.ResolveTaskBranchName(task, TaskWorkflowProfile.Documentation);
        var branch = TaskWorkflowDeliveryExecutor.EnsureExclusiveBranchName(candidate, task.Id, [task,]);
        var reopened = await repo.Manager.EnsureWorktreeAsync(
            repo.Root, task.Id, branch, "main", initial, false, CancellationToken.None, delivery).ConfigureAwait(false);
        await AssertRootAsync(reopened, "docs/shared-t2", initial).ConfigureAwait(false);
        await Assert.That(reopened.WorktreePath).IsEqualTo(handle.WorktreePath);
        await Assert.That(() => repo.Manager.EnsureWorktreeAsync(
            repo.Root, task.Id, requested, "main", initial, false, CancellationToken.None, delivery))
            .Throws<InvalidOperationException>();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task LegacyWriterMustContainRecordedHistoryAsync(bool missingCheckpoint)
    {
        using var repo = new Repository();
        var initial = await repo.InitializeAsync().ConfigureAwait(false);
        await GitAsync(repo.Root, "commit", "--allow-empty", "-m", "recorded base").ConfigureAwait(false);
        var recordedBase = await GitAsync(repo.Root, "rev-parse", "HEAD").ConfigureAwait(false);
        var path = Path.Combine(repo.Root, ".devagents", "worktrees", "feature-test");
        await GitAsync(repo.Root, "worktree", "add", "-b", "feature/test", path, initial).ConfigureAwait(false);
        var delivery = new TaskDeliveryRecord(
            "feature/test", path, TaskDeliveryMode.PullRequest, LastCommitSha: missingCheckpoint ? recordedBase : null,
            BaseCommitSha: missingCheckpoint ? initial : recordedBase);
        var sentinel = await WriteSentinelAsync(path).ConfigureAwait(false);
        var before = await GitAsync(repo.Root, "show-ref").ConfigureAwait(false);
        await Assert.That(() => repo.Manager.EnsureWorktreeAsync(
            repo.Root, 1, delivery.BranchName, "main", recordedBase, false, CancellationToken.None, delivery))
            .Throws<InvalidOperationException>();
        await AssertSentinelAsync(sentinel).ConfigureAwait(false);
        await Assert.That(await GitAsync(repo.Root, "show-ref").ConfigureAwait(false)).IsEqualTo(before);
    }

    private static async Task AssertRootAsync(TaskWorktreeHandle handle, string branch, string expectedBase)
    {
        var top = await GitAsync(handle.WorktreePath, "rev-parse", "--show-toplevel").ConfigureAwait(false);
        await Assert.That(WorkspacePaths.SamePath(top, handle.WorktreePath)).IsTrue();
        await Assert.That(handle.Reused).IsTrue();
        await Assert.That(handle.BaseCommitSha).IsEqualTo(expectedBase);
        var actual = await GitAsync(handle.WorktreePath, "branch", "--show-current").ConfigureAwait(false);
        await Assert.That(actual).IsEqualTo(branch);
    }

    private static async Task<string> WriteSentinelAsync(string directory)
    {
        var path = Path.Combine(directory, "sentinel.bin");
        await File.WriteAllBytesAsync(path, [0, 255, 13, 10,]).ConfigureAwait(false);
        return path;
    }

    private static async Task AssertSentinelAsync(string path)
    {
        await Assert.That(Convert.ToHexString(await File.ReadAllBytesAsync(path).ConfigureAwait(false))).IsEqualTo("00FF0D0A");
    }

    private static async Task<string> GitAsync(string directory, params string[] args)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.Environment["GIT_AUTHOR_NAME"] = "Test";
        start.Environment["GIT_COMMITTER_NAME"] = "Test";
        start.Environment["GIT_AUTHOR_EMAIL"] = "test@example.org";
        start.Environment["GIT_COMMITTER_EMAIL"] = "test@example.org";
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(await error.ConfigureAwait(false));
        }

        return (await output.ConfigureAwait(false)).Trim();
    }

    private sealed class Repository : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("devagents-wt-").FullName;

        public GitTaskWorktreeManager Manager { get; } = new();

        public async Task<string> InitializeAsync()
        {
            await GitAsync(Root, "init", "-b", "main").ConfigureAwait(false);
            await GitAsync(Root, "commit", "--allow-empty", "-m", "initial").ConfigureAwait(false);
            return await GitAsync(Root, "rev-parse", "HEAD").ConfigureAwait(false);
        }

        public Task<TaskWorktreeHandle> EnsureAsync(
            int taskId = 1, string branch = "feature/test", bool readOnly = false, string revision = "main")
        {
            return Manager.EnsureWorktreeAsync(Root, taskId, branch, "main", revision, readOnly, CancellationToken.None);
        }

        public void Dispose()
        {
            foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(Root, recursive: true);
        }
    }
}