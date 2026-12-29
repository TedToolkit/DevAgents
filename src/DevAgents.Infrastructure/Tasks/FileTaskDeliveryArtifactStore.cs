// -----------------------------------------------------------------------
// <copyright file="FileTaskDeliveryArtifactStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Text;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Workspaces;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Tasks;

[Singleton<ITaskDeliveryArtifactStore>]
public sealed partial class FileTaskDeliveryArtifactStore(TimeProvider? time = null) : ITaskDeliveryArtifactStore
{
    private const long MAX_PATCH_BYTES = 2 * 1024 * 1024;

    private static readonly string[] _clearedEnvironmentVariables =
    [
        "DEVAGENTS_TRIAL",
        "DEVAGENTS_TRIAL_LABEL",
        "DEVAGENTS_DELIVERY_ARTIFACTS_DIR",
        "GLAB_TOKEN",
        "GITHUB_TOKEN",
        "GH_TOKEN",
        "GITLAB_TOKEN",
        "DEVAGENTS_GITHUB_TOKEN",
        "DEVAGENTS_GITLAB_TOKEN",
        "OPENAI_API_KEY",
        "CODEX_API_KEY",
        "GEMINI_API_KEY",
        "GOOGLE_API_KEY",
    ];

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <inheritdoc/>
    public async Task<TaskDeliveryArtifactSummary?> StageAsync(
        string checkout,
        int taskId,
        ProjectDeliveryArtifactOptions? options,
        string worktreePath,
        string? verificationArtifactsDir,
        string? baseCommitSha,
        string? candidateCommitSha,
        int retentionHours,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreePath);

        var fullCheckout = Path.GetFullPath(checkout);
        await ProjectStoragePaths.InitializeAsync(fullCheckout, cancellationToken).ConfigureAwait(false);
        var deliveryDir = ProjectStoragePaths.TaskDeliveryDirectory(fullCheckout, taskId);
        var filesDir = ProjectStoragePaths.TaskDeliveryFilesDirectory(fullCheckout, taskId);
        var manifestPath = ProjectStoragePaths.TaskDeliveryManifestFile(fullCheckout, taskId);
        var patchPath = ProjectStoragePaths.TaskDeliveryPatchFile(fullCheckout, taskId);

        Directory.CreateDirectory(deliveryDir);

        // Replace previous heavy artifacts on rework/re-delivery.
        var warningParts = new List<string>();
        var lockedBytes = 0L;
        var lockedCount = 0;
        if (Directory.Exists(filesDir))
        {
            (lockedCount, lockedBytes) = TryDeleteDirectoryFiles(filesDir);
            if (lockedCount > 0)
            {
                warningParts.Add($"Could not replace {lockedCount} locked file(s) from previous delivery.");
            }
        }

        Directory.CreateDirectory(filesDir);

        var maxBytes = Math.Max(1L, options?.MaxSizeMegabytes ?? ProjectDeliveryArtifactOptions.DEFAULT_MAX_SIZE_MEGABYTES)
            * 1024L * 1024L;
        var totalBytes = lockedBytes;
        var entries = new List<TaskDeliveryArtifactEntry>();
        var seenPaths = new HashSet<string>(
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        if (options?.Enabled == true && !string.IsNullOrWhiteSpace(options.PackagingCommand))
        {
            var packagingTempDir = Path.Combine(deliveryDir, "packaging-tmp");
            if (Directory.Exists(packagingTempDir))
            {
                _ = TryDeleteDirectoryFiles(packagingTempDir);
            }

            Directory.CreateDirectory(packagingTempDir);
            try
            {
                var pkgWarning = await RunPackagingCommandAsync(
                    options.PackagingCommand, worktreePath, packagingTempDir, cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(pkgWarning))
                {
                    warningParts.Add(pkgWarning);
                }

                CollectFromDirectory(
                    packagingTempDir, filesDir, maxBytes, ref totalBytes, entries, seenPaths, warningParts);
            }
            finally
            {
                _ = TryDeleteDirectoryFiles(packagingTempDir);
            }
        }

        if (!string.IsNullOrWhiteSpace(verificationArtifactsDir) && Directory.Exists(verificationArtifactsDir))
        {
            CollectFromDirectory(
                verificationArtifactsDir, filesDir, maxBytes, ref totalBytes, entries, seenPaths, warningParts);
        }

        if (options?.Enabled == true && options.IncludePatterns is { Count: > 0, } patterns && Directory.Exists(worktreePath))
        {
            CollectFromWorktreeGlobs(
                worktreePath, patterns, filesDir, maxBytes, ref totalBytes, entries, seenPaths, warningParts);
        }

#if DEBUG
        if (SampleTrial == (fullCheckout, taskId) && candidateCommitSha is not null)
        {
            CollectSampleTrial(filesDir, candidateCommitSha, maxBytes, ref totalBytes, entries, seenPaths, warningParts);
        }
#endif

        var patchCaptured = await TryCaptureDiffPatchAsync(
            worktreePath, baseCommitSha, candidateCommitSha, patchPath, cancellationToken).ConfigureAwait(false);

        if (entries.Count == 0 && warningParts.Count == 0)
        {
            if (Directory.Exists(filesDir) && !Directory.EnumerateFileSystemEntries(filesDir).Any())
            {
                Directory.Delete(filesDir, recursive: false);
            }

            if (!patchCaptured && Directory.Exists(deliveryDir) && !Directory.EnumerateFileSystemEntries(deliveryDir).Any())
            {
                Directory.Delete(deliveryDir, recursive: false);
            }

            return null;
        }

        var now = _time.GetUtcNow();
        DateTimeOffset? expiresAt = retentionHours > 0 ? now.AddHours(retentionHours) : null;
        var warning = warningParts.Count > 0 ? string.Join(" ", warningParts) : null;
        var summary = new TaskDeliveryArtifactSummary(
            filesDir,
            entries.Count + lockedCount,
            totalBytes,
            now,
            IsCleaned: false,
            ReviewedAt: null,
            IsPinned: false,
            CleanedAt: null,
            CleanupReason: null,
            ExpiresAt: expiresAt,
            StagingWarning: warning,
            Entries: entries,
            BundleId: Guid.NewGuid(),
            CandidateSha: candidateCommitSha);

        await WriteManifestAsync(manifestPath, summary, cancellationToken).ConfigureAwait(false);
        return summary;
    }

    /// <inheritdoc/>
    public async Task<TaskDeliveryArtifactSummary> CleanHeavyArtifactsAsync(
        string checkout,
        int taskId,
        TaskDeliveryArtifactSummary current,
        TaskDeliveryArtifactCleanupReason reason,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);
        ArgumentNullException.ThrowIfNull(current);

        var fullCheckout = Path.GetFullPath(checkout);
        var filesDir = string.IsNullOrWhiteSpace(current.StorageDirectory)
            ? ProjectStoragePaths.TaskDeliveryFilesDirectory(fullCheckout, taskId)
            : current.StorageDirectory;
        var manifestPath = ProjectStoragePaths.TaskDeliveryManifestFile(fullCheckout, taskId);

        var (lockedCount, lockedBytes) = Directory.Exists(filesDir)
            ? TryDeleteDirectoryFiles(filesDir)
            : (0, 0L);

        var now = _time.GetUtcNow();
        TaskDeliveryArtifactSummary updated;
        if (lockedCount == 0)
        {
            updated = current with
            {
                IsCleaned = true,
                CleanedAt = now,
                CleanupReason = reason,
                TotalSizeBytes = 0,
                StagingWarning = null,
            };
        }
        else
        {
            updated = current with
            {
                IsCleaned = false,
                FileCount = lockedCount,
                TotalSizeBytes = lockedBytes,
                StagingWarning = $"Deferred cleanup: {lockedCount} file(s) locked and will be retried on next sweep.",
            };
        }

        if (Directory.Exists(Path.GetDirectoryName(manifestPath)))
        {
            await WriteManifestAsync(manifestPath, updated, cancellationToken).ConfigureAwait(false);
        }

        return updated;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<int, TaskDeliveryArtifactSummary>> SweepAsync(
        string checkout,
        IReadOnlyList<PreparedTask> tasks,
        int retentionHours,
        DeliveryReviewCleanupAction reviewAction,
        int quotaMegabytes,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);
        ArgumentNullException.ThrowIfNull(tasks);

        var results = new Dictionary<int, TaskDeliveryArtifactSummary>();
        var now = _time.GetUtcNow();
        var candidates = new List<(int TaskId, TaskDeliveryArtifactSummary Summary)>();

        foreach (var task in tasks)
        {
            if (task.Delivery?.Artifacts is not { IsCleaned: false, } artifacts)
            {
                continue;
            }

            if (task.Delivery.DeliveryPhase == TaskDeliveryPhases.AWAITING_APPROVAL || artifacts.IsPinned)
            {
                continue;
            }

            if (artifacts.ReviewedAt is { } reviewedAt
                && (reviewAction == DeliveryReviewCleanupAction.CleanImmediately
                    || (reviewAction == DeliveryReviewCleanupAction.CleanAfterDelay
                        && now - reviewedAt >= TimeSpan.FromHours(1))))
            {
                results[task.Id] = await CleanHeavyArtifactsAsync(
                    checkout, task.Id, artifacts, TaskDeliveryArtifactCleanupReason.Reviewed, cancellationToken)
                    .ConfigureAwait(false);
                continue;
            }

            var expiresAt = artifacts.ExpiresAt
                ?? (retentionHours > 0 ? artifacts.StagedAt.AddHours(retentionHours) : null);
            if (retentionHours > 0 && expiresAt is { } exp && now >= exp)
            {
                results[task.Id] = await CleanHeavyArtifactsAsync(
                    checkout, task.Id, artifacts, TaskDeliveryArtifactCleanupReason.Expired, cancellationToken)
                    .ConfigureAwait(false);
                continue;
            }

            candidates.Add((task.Id, artifacts));
        }

        if (quotaMegabytes > 0 && candidates.Count > 0)
        {
            var quotaBytes = quotaMegabytes * 1024L * 1024L;
            var totalBytes = candidates.Sum(item => item.Summary.TotalSizeBytes);
            if (totalBytes > quotaBytes)
            {
                // Evict reviewed items first (oldest ReviewedAt), then oldest unreviewed items.
                var ordered = candidates
                    .OrderBy(item => item.Summary.ReviewedAt.HasValue ? 0 : 1)
                    .ThenBy(item => item.Summary.ReviewedAt ?? item.Summary.StagedAt)
                    .ToArray();

                foreach (var (taskId, summary) in ordered)
                {
                    if (totalBytes <= quotaBytes)
                    {
                        break;
                    }

                    var cleaned = await CleanHeavyArtifactsAsync(
                        checkout, taskId, summary, TaskDeliveryArtifactCleanupReason.QuotaExceeded, cancellationToken)
                        .ConfigureAwait(false);
                    results[taskId] = cleaned;
                    totalBytes -= Math.Max(0L, summary.TotalSizeBytes - cleaned.TotalSizeBytes);
                }
            }
        }

        return results;
    }

    private static void CollectFromDirectory(
        string sourceRoot,
        string destinationRoot,
        long maxBytes,
        ref long totalBytes,
        List<TaskDeliveryArtifactEntry> entries,
        HashSet<string> seenPaths,
        List<string> warnings,
        string prefix = "",
        IEnumerable<string>? selectedFiles = null)
    {
        var fullSource = Path.GetFullPath(sourceRoot);
        foreach (var file in selectedFiles ?? Directory.EnumerateFiles(fullSource, "*", SearchOption.AllDirectories))
        {
            var info = new FileInfo(file);
            if (info.LinkTarget is not null)
            {
                continue;
            }

            var relative = prefix + Path.GetRelativePath(fullSource, file).Replace('\\', '/');
            if (!IsSafeRelativePath(relative) || !seenPaths.Add(relative))
            {
                continue;
            }

            if (totalBytes + info.Length > maxBytes)
            {
                warnings.Add($"Artifact staging size cap ({maxBytes / (1024 * 1024)} MB) reached; remaining files skipped.");
                break;
            }

            var destination = Path.GetFullPath(Path.Combine(destinationRoot, relative));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, overwrite: true);
            totalBytes += info.Length;
            entries.Add(new(relative, CategorizeFile(relative), info.Length, Sha256: FileDigest(destination)));
        }
    }

    private static void CollectFromWorktreeGlobs(
        string worktreePath,
        IReadOnlyList<string> patterns,
        string destinationRoot,
        long maxBytes,
        ref long totalBytes,
        List<TaskDeliveryArtifactEntry> entries,
        HashSet<string> seenPaths,
        List<string> warnings)
    {
        var fullRoot = Path.GetFullPath(worktreePath);
        var candidates = new List<string>();
        foreach (var file in Directory.EnumerateFiles(fullRoot, "*", SearchOption.AllDirectories))
        {
            var info = new FileInfo(file);
            if (info.LinkTarget is not null)
            {
                continue;
            }

            var relative = Path.GetRelativePath(fullRoot, file).Replace('\\', '/');
            if (relative.StartsWith(".git/", StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith(".devagents/", StringComparison.OrdinalIgnoreCase)
                || !IsSafeRelativePath(relative))
            {
                continue;
            }

            candidates.Add(relative);
        }

        var matchResult = GitIgnoreMatcher.Match(candidates, patterns);
        foreach (var relative in matchResult.MatchedPaths)
        {
            if (!seenPaths.Add(relative))
            {
                continue;
            }

            var source = Path.GetFullPath(Path.Combine(fullRoot, relative));
            var info = new FileInfo(source);
            if (!info.Exists)
            {
                continue;
            }

            if (totalBytes + info.Length > maxBytes)
            {
                warnings.Add($"Artifact staging size cap ({maxBytes / (1024 * 1024)} MB) reached; remaining files skipped.");
                break;
            }

            var destination = Path.GetFullPath(Path.Combine(destinationRoot, relative));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(source, destination, overwrite: true);
            totalBytes += info.Length;
            entries.Add(new(relative, CategorizeFile(relative), info.Length, Sha256: FileDigest(destination)));
        }
    }

    private static async Task<string?> RunPackagingCommandAsync(
        string command,
        string workingDirectory,
        string outputDirectory,
        CancellationToken cancellationToken)
    {
        var fileName = OperatingSystem.IsWindows() ? "pwsh" : "sh";
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (OperatingSystem.IsWindows())
        {
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-NonInteractive");
            startInfo.ArgumentList.Add("-Command");
        }
        else
        {
            startInfo.ArgumentList.Add("-c");
        }

        startInfo.ArgumentList.Add(command);
        foreach (var variable in _clearedEnvironmentVariables)
        {
            startInfo.Environment[variable] = "";
        }

        startInfo.Environment["DEVAGENTS_DELIVERY_ARTIFACTS_DIR"] = outputDirectory;

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return "Could not launch delivery packaging command.";
            }

            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            _ = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            return process.ExitCode == 0
                ? null
                : $"Delivery packaging command exited with code {process.ExitCode}: {stderr.Trim()}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            return $"Delivery packaging command failed: {ex.Message}";
        }
    }

    private static async Task<bool> TryCaptureDiffPatchAsync(
        string worktreePath,
        string? baseCommitSha,
        string? candidateCommitSha,
        string patchPath,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(candidateCommitSha) || !Directory.Exists(worktreePath))
        {
            return false;
        }

        string[] args = !string.IsNullOrWhiteSpace(baseCommitSha)
            ? ["diff", "--unified=3", "--no-color", baseCommitSha, candidateCommitSha,]
            : ["show", "--unified=3", "--no-color", "--format=", candidateCommitSha,];

        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = worktreePath,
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

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return false;
            }

            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            _ = await stderrTask.ConfigureAwait(false);
            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout))
            {
                return false;
            }

            var bytes = Encoding.UTF8.GetBytes(stdout);
            if (bytes.Length > MAX_PATCH_BYTES)
            {
                bytes = bytes[..checked((int)MAX_PATCH_BYTES)];
            }

            await ProjectStoragePaths.WriteAtomicAsync(patchPath, bytes, overwrite: true, cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            return false;
        }
    }

    private static (int LockedCount, long LockedBytes) TryDeleteDirectoryFiles(string directory)
    {
        var lockedCount = 0;
        var lockedBytes = 0L;
        if (!Directory.Exists(directory))
        {
            return (0, 0);
        }

        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                lockedCount++;
                try
                {
                    lockedBytes += new FileInfo(file).Length;
                }
                catch (IOException)
                {
                    // Ignore stat error on locked file.
                }
            }
        }

        foreach (var subDir in Directory.EnumerateDirectories(directory, "*", SearchOption.AllDirectories)
            .OrderByDescending(path => path.Length))
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(subDir).Any())
                {
                    Directory.Delete(subDir, recursive: false);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Keep non-empty or locked directory.
            }
        }

        try
        {
            if (!Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory, recursive: false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep directory if locked files remain.
        }

        return (lockedCount, lockedBytes);
    }

    private static Task WriteManifestAsync(
        string manifestPath,
        TaskDeliveryArtifactSummary summary,
        in CancellationToken cancellationToken)
    {
        return ProjectStoragePaths.WriteAtomicAsync(
            manifestPath,
            (stream, token) => JsonSerializer.SerializeAsync(
                stream, summary, DeliveryArtifactJsonContext.Default.TaskDeliveryArtifactSummary, token),
            overwrite: true,
            cancellationToken);
    }

    private static TaskDeliveryArtifactCategory CategorizeFile(string relativePath)
    {
        var ext = Path.GetExtension(relativePath).ToUpperInvariant();
        if (ext is ".EXE" or ".DLL" or ".MSI" or ".MSIX" or ".NUPKG" or ".SNUPKG" or ".DMG" or ".APPIMAGE" or ".DEB" or ".RPM"
            or ".ZIP" or ".TAR" or ".GZ" or ".WHL" or ".JAR" or ".APK" or ".IPA")
        {
            return TaskDeliveryArtifactCategory.CompiledOutput;
        }

        if (ext is ".TRX" or ".XML" or ".HTML" or ".HTM" or ".JSON" or ".SARIF" or ".COVERAGE")
        {
            return TaskDeliveryArtifactCategory.VerificationReport;
        }

        if (ext is ".LOG" or ".TXT" or ".PNG" or ".JPG" or ".JPEG" or ".WEBP" or ".GIF" or ".MP4" or ".WEBM")
        {
            return TaskDeliveryArtifactCategory.LogsAndMedia;
        }

        if (ext is ".PATCH" or ".DIFF")
        {
            return TaskDeliveryArtifactCategory.DiffPatch;
        }

        return TaskDeliveryArtifactCategory.Other;
    }

    private static bool IsSafeRelativePath(string relative)
    {
        return !string.IsNullOrWhiteSpace(relative)
            && !Path.IsPathRooted(relative)
            && relative != "."
            && relative != ".."
            && !relative.StartsWith("../", StringComparison.Ordinal)
            && !relative.Contains("/../", StringComparison.Ordinal);
    }
}