// -----------------------------------------------------------------------
// <copyright file="GitTaskDeliveryDiffReader.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Globalization;
using System.Text;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Workspaces;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Tasks;

[Singleton<ITaskDeliveryDiffReader>]
public sealed class GitTaskDeliveryDiffReader : ITaskDeliveryDiffReader
{
    private const int DEFAULT_MAX_LINES = 800;

    private const int DEFAULT_MAX_BYTES = 128 * 1024;

    /// <inheritdoc/>
    public async Task<TaskDeliveryDiffSummary> ReadSummaryAsync(
        string checkout,
        TaskDeliveryRecord delivery,
        int taskId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);
        ArgumentNullException.ThrowIfNull(delivery);

        var fullCheckout = Path.GetFullPath(checkout);
        var (gitDir, hasHead) = await ResolveGitDirectoryAsync(fullCheckout, delivery, cancellationToken).ConfigureAwait(false);

        if (hasHead)
        {
            var hasBase = await CommitExistsAsync(gitDir, delivery.BaseCommitSha, cancellationToken).ConfigureAwait(false);
            var baseSha = hasBase ? delivery.BaseCommitSha! : null;
            var numstatArgs = baseSha is not null
                ? new[] { "diff", "--numstat", "--find-renames", baseSha, delivery.LastCommitSha!, }
                : new[] { "show", "--numstat", "--find-renames", "--format=", delivery.LastCommitSha!, };
            var statusArgs = baseSha is not null
                ? new[] { "diff", "--name-status", "--find-renames", baseSha, delivery.LastCommitSha!, }
                : new[] { "show", "--name-status", "--find-renames", "--format=", delivery.LastCommitSha!, };

            var numstatTask = RunGitAsync(gitDir, numstatArgs, cancellationToken);
            var statusTask = RunGitAsync(gitDir, statusArgs, cancellationToken);
            await Task.WhenAll(numstatTask, statusTask).ConfigureAwait(false);
            var numstatResult = await numstatTask.ConfigureAwait(false);
            var statusResult = await statusTask.ConfigureAwait(false);
            if (numstatResult.ExitCode == 0 && statusResult.ExitCode == 0)
            {
                var files = ParseGitSummary(numstatResult.Stdout, statusResult.Stdout);
                return new(
                    IsAvailable: true,
                    Files: files,
                    TotalInsertions: files.Sum(f => f.Insertions),
                    TotalDeletions: files.Sum(f => f.Deletions),
                    Source: "Git");
            }
        }

        var patchPath = ProjectStoragePaths.TaskDeliveryPatchFile(fullCheckout, taskId);
        if (File.Exists(patchPath))
        {
            var patchText = await File.ReadAllTextAsync(patchPath, cancellationToken).ConfigureAwait(false);
            var files = ParsePatchSummary(patchText);
            return new(
                IsAvailable: true,
                Files: files,
                TotalInsertions: files.Sum(f => f.Insertions),
                TotalDeletions: files.Sum(f => f.Deletions),
                Source: "PatchFallback");
        }

        var reason = delivery.PullRequestUrl is not null
            ? "Local commit objects are no longer reachable. Open the pull request in your browser to inspect the diff."
            : "Local commit objects are no longer reachable and no diff snapshot was retained.";
        return new(false, [], 0, 0, "Unavailable", reason);
    }

    /// <inheritdoc/>
    public async Task<TaskDeliveryFileDiff> ReadFileDiffAsync(
        string checkout,
        TaskDeliveryRecord delivery,
        int taskId,
        string filePath,
        bool loadFull,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);
        ArgumentNullException.ThrowIfNull(delivery);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var normalizedPath = filePath.Trim().Replace('\\', '/');
        var fullCheckout = Path.GetFullPath(checkout);
        var (gitDir, hasHead) = await ResolveGitDirectoryAsync(fullCheckout, delivery, cancellationToken).ConfigureAwait(false);

        string? rawDiff = null;
        if (hasHead)
        {
            var hasBase = await CommitExistsAsync(gitDir, delivery.BaseCommitSha, cancellationToken).ConfigureAwait(false);
            var args = hasBase
                ? new[] { "diff", "--unified=3", "--no-color", delivery.BaseCommitSha!, delivery.LastCommitSha!, "--", normalizedPath, }
                : new[] { "show", "--unified=3", "--no-color", "--format=", delivery.LastCommitSha!, "--", normalizedPath, };
            var result = await RunGitAsync(gitDir, args, cancellationToken).ConfigureAwait(false);
            if (result.ExitCode == 0)
            {
                rawDiff = result.Stdout;
            }
        }

        if (rawDiff is null)
        {
            var patchPath = ProjectStoragePaths.TaskDeliveryPatchFile(fullCheckout, taskId);
            if (File.Exists(patchPath))
            {
                var patchText = await File.ReadAllTextAsync(patchPath, cancellationToken).ConfigureAwait(false);
                rawDiff = ExtractFileSectionFromPatch(patchText, normalizedPath);
            }
        }

        if (rawDiff is null)
        {
            return new(normalizedPath, false, false, 0, "", "Diff content is unavailable for this file.");
        }

        if (rawDiff.Contains("GIT binary patch", StringComparison.Ordinal)
            || rawDiff.Contains("Binary files ", StringComparison.Ordinal))
        {
            return new(normalizedPath, IsBinary: true, IsTruncated: false, 0, "",
                "Binary file diff is not displayed inline.");
        }

        return ApplyTruncation(normalizedPath, rawDiff, loadFull);
    }

    private static TaskDeliveryFileDiff ApplyTruncation(string path, string rawDiff, bool loadFull)
    {
        var normalized = rawDiff.Replace("\r\n", "\n", StringComparison.Ordinal);
        var lines = normalized.Split('\n');
        var totalLines = lines.Length;
        if (loadFull)
        {
            return new(path, IsBinary: false, IsTruncated: false, totalLines, normalized);
        }

        var byteCount = Encoding.UTF8.GetByteCount(normalized);
        if (totalLines <= DEFAULT_MAX_LINES && byteCount <= DEFAULT_MAX_BYTES)
        {
            return new(path, IsBinary: false, IsTruncated: false, totalLines, normalized);
        }

        var sb = new StringBuilder();
        var usedBytes = 0;
        var count = 0;
        foreach (var line in lines)
        {
            if (count >= DEFAULT_MAX_LINES)
            {
                break;
            }

            var lineBytes = Encoding.UTF8.GetByteCount(line) + 1;
            if (usedBytes + lineBytes > DEFAULT_MAX_BYTES && count > 0)
            {
                break;
            }

            if (count > 0)
            {
                sb.Append('\n');
            }

            sb.Append(line);
            usedBytes += lineBytes;
            count++;
        }

        return new(
            path,
            IsBinary: false,
            IsTruncated: true,
            totalLines,
            sb.ToString(),
            $"Showing {count} of {totalLines} lines.");
    }

    private static List<TaskDeliveryDiffFileEntry> ParseGitSummary(string numstatOutput, string statusOutput)
    {
        var statuses = new Dictionary<string, (TaskDeliveryDiffFileStatus Status, string? PreviousPath)>(StringComparer.Ordinal);
        var statusLines = statusOutput.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        foreach (var line in statusLines)
        {
            var parts = line.Split('\t');
            if (parts.Length < 2)
            {
                continue;
            }

            var code = parts[0];
            if ((code.StartsWith('R', StringComparison.Ordinal) || code.StartsWith('C', StringComparison.Ordinal))
                && parts.Length >= 3)
            {
                var status = code.StartsWith('R', StringComparison.Ordinal)
                    ? TaskDeliveryDiffFileStatus.Renamed
                    : TaskDeliveryDiffFileStatus.Copied;
                statuses[parts[2]] = (status, parts[1]);
            }
            else
            {
                var status = code[0] switch
                {
                    'A' => TaskDeliveryDiffFileStatus.Added,
                    'D' => TaskDeliveryDiffFileStatus.Deleted,
                    _ => TaskDeliveryDiffFileStatus.Modified,
                };
                statuses[parts[1]] = (status, null);
            }
        }

        var result = new List<TaskDeliveryDiffFileEntry>();
        var numstatLines = numstatOutput.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        foreach (var line in numstatLines)
        {
            var parts = line.Split('\t');
            if (parts.Length < 3)
            {
                continue;
            }

            var isBinary = parts[0] == "-" || parts[1] == "-";
            var ins = 0;
            if (!isBinary && int.TryParse(parts[0], CultureInfo.InvariantCulture, out var parsedIns))
            {
                ins = parsedIns;
            }

            var del = 0;
            if (!isBinary && int.TryParse(parts[1], CultureInfo.InvariantCulture, out var parsedDel))
            {
                del = parsedDel;
            }

            var path = parts.Length >= 4 ? parts[3] : parts[2];
            var (status, previous) = statuses.TryGetValue(path, out var info)
                ? info
                : (TaskDeliveryDiffFileStatus.Modified, null);
            if (isBinary)
            {
                status = TaskDeliveryDiffFileStatus.Binary;
            }

            result.Add(new(path, status, ins, del, isBinary, previous));
        }

        return result;
    }

    private static List<TaskDeliveryDiffFileEntry> ParsePatchSummary(string patchText)
    {
        var files = new List<TaskDeliveryDiffFileEntry>();
        string? currentPath = null;
        var status = TaskDeliveryDiffFileStatus.Modified;
        var ins = 0;
        var del = 0;
        var isBinary = false;

        void Flush()
        {
            if (currentPath is null)
            {
                return;
            }

            files.Add(new(currentPath, isBinary ? TaskDeliveryDiffFileStatus.Binary : status, ins, del, isBinary));
        }

        foreach (var line in patchText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                Flush();
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                currentPath = parts.Length >= 4 && parts[3].StartsWith("b/", StringComparison.Ordinal)
                    ? parts[3][2..]
                    : parts.LastOrDefault() ?? "unknown";
                status = TaskDeliveryDiffFileStatus.Modified;
                ins = 0;
                del = 0;
                isBinary = false;
                continue;
            }

            if (currentPath is null)
            {
                continue;
            }

            if (line.StartsWith("new file mode ", StringComparison.Ordinal))
            {
                status = TaskDeliveryDiffFileStatus.Added;
            }
            else if (line.StartsWith("deleted file mode ", StringComparison.Ordinal))
            {
                status = TaskDeliveryDiffFileStatus.Deleted;
            }
            else if (line.StartsWith("rename from ", StringComparison.Ordinal))
            {
                status = TaskDeliveryDiffFileStatus.Renamed;
            }
            else if (line.StartsWith("GIT binary patch", StringComparison.Ordinal)
                || line.StartsWith("Binary files ", StringComparison.Ordinal))
            {
                isBinary = true;
            }
            else if (line.StartsWith('+', StringComparison.Ordinal) && !line.StartsWith("+++ ", StringComparison.Ordinal))
            {
                ins++;
            }
            else if (line.StartsWith('-', StringComparison.Ordinal) && !line.StartsWith("--- ", StringComparison.Ordinal))
            {
                del++;
            }
        }

        Flush();
        return files;
    }

    private static string? ExtractFileSectionFromPatch(string patchText, string filePath)
    {
        var lines = patchText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var capturing = false;
        var sb = new StringBuilder();
        foreach (var line in lines)
        {
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                if (capturing)
                {
                    break;
                }

                if (line.EndsWith($" b/{filePath}", StringComparison.Ordinal))
                {
                    capturing = true;
                }
            }

            if (capturing)
            {
                if (sb.Length > 0)
                {
                    sb.Append('\n');
                }

                sb.Append(line);
            }
        }

        return capturing ? sb.ToString() : null;
    }

    private static async Task<(string GitDir, bool HasHead)> ResolveGitDirectoryAsync(
        string fullCheckout,
        TaskDeliveryRecord delivery,
        CancellationToken cancellationToken)
    {
        if (await CommitExistsAsync(fullCheckout, delivery.LastCommitSha, cancellationToken).ConfigureAwait(false))
        {
            return (fullCheckout, true);
        }

        if (!string.IsNullOrWhiteSpace(delivery.WorktreePath) && Directory.Exists(delivery.WorktreePath))
        {
            var fullWorktree = Path.GetFullPath(delivery.WorktreePath);
            if (await CommitExistsAsync(fullWorktree, delivery.LastCommitSha, cancellationToken).ConfigureAwait(false))
            {
                return (fullWorktree, true);
            }
        }

        return (fullCheckout, false);
    }

    private static async Task<bool> CommitExistsAsync(string checkout, string? sha, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sha) || !Directory.Exists(checkout))
        {
            return false;
        }

        var result = await RunGitAsync(checkout, ["rev-parse", "--verify", $"{sha}^{{commit}}",], cancellationToken)
            .ConfigureAwait(false);
        return result.ExitCode == 0;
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

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start git.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return (process.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false));
    }
}