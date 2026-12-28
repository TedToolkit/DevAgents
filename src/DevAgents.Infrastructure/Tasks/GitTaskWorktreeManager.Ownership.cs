// -----------------------------------------------------------------------
// <copyright file="GitTaskWorktreeManager.Ownership.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using DevAgents.Agents.Planning;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Application.Workspaces;
using DevAgents.Infrastructure.Persistence;
using DevAgents.Infrastructure.Workspaces;

namespace DevAgents.Infrastructure.Tasks;

public sealed partial class GitTaskWorktreeManager
{
    public async Task<TaskWorktreeHandle> EnsureWorktreeAsync(
        string checkout, int taskId, string branchName, string targetBranch, string targetRevision, bool readOnly,
        CancellationToken cancellationToken, TaskDeliveryRecord? delivery = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);
        ArgumentException.ThrowIfNullOrWhiteSpace(branchName);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetRevision);

        var root = WorkspacePaths.Resolve(checkout, ".");
        var common = await GetCommonDirectoryAsync(root, cancellationToken).ConfigureAwait(false);
        var gate = await AcquireWorktreeGateAsync(common, cancellationToken).ConfigureAwait(false);
        await using var lifetime = gate.ConfigureAwait(false);
        await ProjectStoragePaths.InitializeAsync(root, cancellationToken).ConfigureAwait(false);
        var directory = ProjectStoragePaths.SubdirectoryFor(root, "worktrees");
        Directory.CreateDirectory(directory);

        var path = Path.Combine(directory, TaskBranchNamer.ToWorktreeFolderName(taskId, branchName));
        if (delivery is not null && delivery.BranchName != branchName)
        {
            throw new InvalidOperationException($"The recorded branch for Task &{taskId} is no longer exclusive.");
        }

        var legacy = delivery is not null && !WorkspacePaths.SamePath(path, delivery.WorktreePath);
        if (legacy)
        {
            path = LegacyPaths(directory, taskId, branchName)
                .FirstOrDefault(candidate => WorkspacePaths.SamePath(candidate, delivery!.WorktreePath))
                ?? throw new InvalidOperationException($"Unexpected worktree path for Task &{taskId}.");
        }

        var reuse = Directory.Exists(path);
        if (new DirectoryInfo(path).LinkTarget is not null || File.Exists(path) || (!reuse && delivery is not null))
        {
            throw new InvalidOperationException($"Task &{taskId} worktree is missing or replaced at `{path}`.");
        }

        var requestedRevision = readOnly && targetRevision == targetBranch
            ? delivery?.BaseCommitSha ?? targetRevision
            : targetRevision;
        var revision = await ResolveRevisionAsync(root, requestedRevision, targetBranch, readOnly, cancellationToken)
            .ConfigureAwait(false);
        if (!reuse)
        {
            await AddWorktreeAsync(root, path, branchName, revision, readOnly, cancellationToken).ConfigureAwait(false);
        }

        // Once Git has created a branch and checkout, finish recording ownership even if the caller cancels.
        var inspectionToken = reuse ? cancellationToken : CancellationToken.None;
        var registration = await InspectLinkedWorktreeAsync(root, common, path, inspectionToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Unverified linked worktree at `{path}`.");
        var owner = await ReadOwnerAsync(registration, inspectionToken).ConfigureAwait(false);
        var recordedBase = delivery?.BaseCommitSha;
        var baseSha = recordedBase ?? owner?.BaseCommitSha ?? revision;
        var expected = new WorktreeOwner(taskId, branchName, readOnly, baseSha);
        var hasEvidence = owner is null
            ? !reuse || (legacy && recordedBase is not null)
            : owner.Matches(expected);
        if (!hasEvidence || !registration.Matches(expected) || (readOnly && revision != baseSha))
        {
            throw new InvalidOperationException($"Cannot verify ownership or revision of Task &{taskId} worktree at `{path}`.");
        }

        if (baseSha != revision)
        {
            await VerifyRecordedBaseAsync(root, baseSha, cancellationToken).ConfigureAwait(false);
        }

        if (legacy && owner is null && !readOnly)
        {
            await VerifyLegacyHistoryAsync(root, baseSha, registration.Head, cancellationToken).ConfigureAwait(false);
            if (delivery?.LastCommitSha is { Length: > 0, } checkpoint && checkpoint != baseSha)
            {
                await VerifyLegacyHistoryAsync(root, checkpoint, registration.Head, cancellationToken).ConfigureAwait(false);
            }
        }

        if (owner is null)
        {
            await ClaimAsync(registration, expected, common, legacy).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new(root, path, branchName, baseSha, Reused: reuse);
    }

    private static async Task VerifyRecordedBaseAsync(string root, string sha, CancellationToken cancellationToken)
    {
        var commit = await RunGitAsync(root, ["rev-parse", "--verify", "--end-of-options", $"{sha}^{{commit}}",],
            cancellationToken).ConfigureAwait(false);
        if (commit.ExitCode == 0 && commit.Stdout.Trim() == sha)
        {
            return;
        }

        throw new InvalidOperationException("Invalid recorded Task worktree base.");
    }

    private static async Task VerifyLegacyHistoryAsync(
        string root, string recordedCommit, string head, CancellationToken cancellationToken)
    {
        var result = await RunGitAsync(root, [
            "--no-replace-objects", "merge-base", "--is-ancestor", "--", recordedCommit, head,
        ], cancellationToken).ConfigureAwait(false);
        if (result.ExitCode == 0)
        {
            return;
        }

        throw new InvalidOperationException("Legacy Task worktree history does not contain the recorded commit.");
    }

    private static async Task AddWorktreeAsync(
        string root, string path, string branchName, string revision, bool readOnly, CancellationToken cancellationToken)
    {
        var hooks = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
        string[] mode = readOnly ? ["--detach",] : ["-b", branchName,];
        var result = await RunGitAsync(root, [
            "--no-replace-objects", "--no-lazy-fetch", "-c", $"core.hooksPath={hooks}",
            "worktree", "add", .. mode, "--", path, revision,
        ], cancellationToken).ConfigureAwait(false);
        if (result.ExitCode == 0)
        {
            return;
        }

        throw new InvalidOperationException($"Could not allocate isolated worktree: {result.Stderr.Trim()}");
    }

    private static async Task<string> GetCommonDirectoryAsync(string root, CancellationToken cancellationToken)
    {
        var result = await RunGitAsync(root, [
            "rev-parse", "--path-format=absolute", "--show-toplevel", "--git-common-dir",
        ], cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0 || result.Stdout.TrimEnd('\r', '\n').ReplaceLineEndings("\n").Split('\n')
            is not [var top, var common,] || !WorkspacePaths.SamePath(top, root))
        {
            throw new InvalidOperationException($"Expected a Git checkout root at `{root}`.");
        }

        return WorkspacePaths.Resolve(common, ".");
    }

    private static Task<Stream> AcquireWorktreeGateAsync(string common, in CancellationToken cancellationToken)
    {
        return FileLock.AcquireAsync(Path.Combine(common, "devagents-worktrees.lock"),
            TimeSpan.FromMinutes(2), TimeSpan.FromMilliseconds(100), cancellationToken);
    }

    private static async Task<Registration?> InspectLinkedWorktreeAsync(
        string root, string common, string path, CancellationToken cancellationToken)
    {
        var pointer = new FileInfo(Path.Combine(path, ".git"));
        if (new DirectoryInfo(path).LinkTarget is not null || !pointer.Exists || pointer.LinkTarget is not null)
        {
            return null;
        }

        var probe = await RunGitAsync(path, [
            "rev-parse", "--path-format=absolute", "--show-toplevel", "--git-common-dir", "--absolute-git-dir",
            "HEAD", "--symbolic-full-name", "HEAD",
        ], cancellationToken).ConfigureAwait(false);
        if (probe.ExitCode != 0 || probe.Stdout.TrimEnd('\r', '\n').ReplaceLineEndings("\n").Split('\n')
            is not [var top, var owner, var admin, var head, var reference,]
            || !WorkspacePaths.SamePath(path, top) || !WorkspacePaths.SamePath(common, owner)
            || !WorkspacePaths.SamePath(Path.GetDirectoryName(admin), Path.Combine(common, "worktrees"))
            || new DirectoryInfo(admin).LinkTarget is not null)
        {
            return null;
        }

        // Check the owning repository's registration independently of the candidate's .git pointer.
        var list = await RunGitAsync(root, ["worktree", "list", "--porcelain", "-z",], cancellationToken)
            .ConfigureAwait(false);
        var state = reference == "HEAD" ? "detached" : $"branch {reference}";
        if (list.ExitCode != 0 || !list.Stdout.Split("\0\0", StringSplitOptions.RemoveEmptyEntries)
            .Select(entry => entry.Split('\0'))
            .Any(fields => fields is [var location, var commit, var branch, ..]
                && location.StartsWith("worktree ", StringComparison.Ordinal)
                && commit == $"HEAD {head}" && branch == state
                && WorkspacePaths.SamePath(location["worktree ".Length..], path)))
        {
            return null;
        }

        return new(path, Path.Combine(admin, "devagents-owner"), head, reference);
    }

    private sealed record Registration(string Path, string OwnerPath, string Head, string Reference)
    {
        public bool Matches(WorktreeOwner owner)
        {
            return owner.ReadOnly
                ? Reference == "HEAD" && Head == owner.BaseCommitSha
                : Reference == $"refs/heads/{owner.BranchName}";
        }
    }

    private sealed record WorktreeOwner(int TaskId, string BranchName, bool ReadOnly, string BaseCommitSha)
    {
        public bool Matches(WorktreeOwner expected)
        {
            // Delivery can advance the base of a writer after a successful rebase.
            return TaskId == expected.TaskId && BranchName == expected.BranchName && ReadOnly == expected.ReadOnly
                && (!ReadOnly || BaseCommitSha == expected.BaseCommitSha);
        }

        public byte[] Serialize(in Guid instance)
        {
            return Encoding.UTF8.GetBytes(
                FormattableString.Invariant($"{TaskId}\n{BranchName}\n{ReadOnly}\n{BaseCommitSha}\n{instance:N}"));
        }
    }

    private static async Task ClaimAsync(Registration registration, WorktreeOwner owner, string common, bool legacy)
    {
        var instance = Guid.NewGuid();
        var content = owner.Serialize(instance);
        if (legacy)
        {
            // Git removes the worktree admin directory on removal. Keep first adoption evidence outside it.
            var claim = Path.Combine(common, FormattableString.Invariant($"devagents-legacy-task-{owner.TaskId}"));
            if (File.Exists(claim))
            {
                throw new InvalidOperationException("The previously adopted Task worktree was replaced.");
            }

            await ProjectStoragePaths.WriteAtomicAsync(claim, content, false, CancellationToken.None).ConfigureAwait(false);
        }

        var local = await ProjectStoragePaths.InitializeAsync(registration.Path, CancellationToken.None).ConfigureAwait(false);
        await ProjectStoragePaths.WriteAtomicAsync(
            Path.Combine(local, "worktree-id"), instance.ToByteArray(), false, CancellationToken.None).ConfigureAwait(false);
        await ProjectStoragePaths.WriteAtomicAsync(registration.OwnerPath, content, false, CancellationToken.None)
            .ConfigureAwait(false);
    }

    private static async Task<WorktreeOwner?> ReadOwnerAsync(Registration registration, CancellationToken cancellationToken)
    {
        var path = registration.OwnerPath;
        ProjectStoragePaths.RequireOrdinaryFile(path);
        if (!File.Exists(path))
        {
            return null;
        }

        var text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        var local = Path.Combine(ProjectStoragePaths.DirectoryFor(registration.Path), "worktree-id");
        ProjectStoragePaths.RequireOrdinaryFile(local);
        if (text.Split('\n') is [var id, var branch, var mode, var sha, var instance,]
            && Guid.TryParseExact(instance, "N", out var nonce) && File.Exists(local)
            && (await File.ReadAllBytesAsync(local, cancellationToken).ConfigureAwait(false)).SequenceEqual(nonce.ToByteArray())
            && int.TryParse(id, CultureInfo.InvariantCulture, out var taskId) && bool.TryParse(mode, out var readOnly)
            && sha.Length is 40 or 64 && sha.All(char.IsAsciiHexDigit))
        {
            return new(taskId, branch, readOnly, sha);
        }

        throw new InvalidOperationException("Invalid Task worktree ownership record.");
    }

    private static IEnumerable<string> LegacyPaths(string directory, int taskId, string branchName)
    {
        yield return Path.Combine(directory, TaskBranchNamer.ToWorktreeFolderName(branchName));
        yield return Path.Combine(directory, FormattableString.Invariant($"task-{taskId}"));
    }

    public async Task<string?> RemoveWorktreeAsync(
        string checkout, int taskId, string? branchName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(checkout) || string.IsNullOrWhiteSpace(branchName))
        {
            return null;
        }

        var root = WorkspacePaths.Resolve(checkout, ".");
        var directory = ProjectStoragePaths.SubdirectoryFor(root, "worktrees");
        var common = await GetCommonDirectoryAsync(root, cancellationToken).ConfigureAwait(false);
        var gate = await AcquireWorktreeGateAsync(common, cancellationToken).ConfigureAwait(false);
        await using var lifetime = gate.ConfigureAwait(false);
        var current = Path.Combine(directory, TaskBranchNamer.ToWorktreeFolderName(taskId, branchName));
        foreach (var path in LegacyPaths(directory, taskId, branchName).Prepend(current))
        {
            var registration = await InspectLinkedWorktreeAsync(root, common, path, cancellationToken).ConfigureAwait(false);
            if (registration is null)
            {
                continue;
            }

            var owner = await ReadOwnerAsync(registration, cancellationToken).ConfigureAwait(false);
            if (owner?.TaskId == taskId && owner.BranchName == branchName && registration.Matches(owner))
            {
                var result = await RunGitAsync(root, ["worktree", "remove", "--force", "--", path,], cancellationToken)
                    .ConfigureAwait(false);
                return result.ExitCode == 0 && !owner.ReadOnly ? branchName : null;
            }
        }

        return null;
    }
}