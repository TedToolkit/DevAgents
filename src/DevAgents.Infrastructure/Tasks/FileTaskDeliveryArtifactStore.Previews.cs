// -----------------------------------------------------------------------
// <copyright file="FileTaskDeliveryArtifactStore.Previews.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Infrastructure.Workspaces;

namespace DevAgents.Infrastructure.Tasks;

public sealed partial class FileTaskDeliveryArtifactStore
{
    public string PrepareVerificationDirectory(string checkout, int taskId)
    {
        var path = ProjectStoragePaths.TaskDeliveryTempDirectory(checkout, taskId);
        ProjectStoragePaths.RequireOrdinaryDirectory(path);
        if (Directory.Exists(path))
        {
            // Never carry a failed or superseded attempt's outputs into this verification.
            Directory.Delete(path, recursive: true);
        }

        return path;
    }

    public async Task<IReadOnlyList<TaskDeliveryPreview>> ReadPreviewsAsync(
        string checkout, int taskId, TaskDeliveryArtifactSummary summary, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(summary);
        var root = await VerifyBundleAsync(checkout, taskId, summary, cancellationToken).ConfigureAwait(false);
        var previews = new List<TaskDeliveryPreview>();
        if (summary.Entries?.Any(e => e.RelativePath.StartsWith(DeliveryTrial.PREFIX, StringComparison.Ordinal)) == true)
        {
            var label = ReadTrial(root, summary);
            previews.Add(new(DeliveryTrial.Executable, CanRun: true, Caption: $"Debug · {label}"));
        }

        var captions = (summary.Entries ?? [])
            .Where(item => item.SizeBytes <= 4096 && item.RelativePath.EndsWith(".txt", StringComparison.Ordinal))
            .ToDictionary(item => item.RelativePath, StringComparer.Ordinal);
        long remaining = 12 * 1024 * 1024;
        foreach (var entry in summary.Entries ?? [])
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = entry.RelativePath;
            if (name.StartsWith(DeliveryTrial.PREFIX, StringComparison.Ordinal))
            {
                continue;
            }

            var extension = Path.GetExtension(name).ToUpperInvariant();
            var image = extension is ".PNG" or ".JPG" or ".JPEG";
            var example = extension == ".HTTP" || Path.GetFileName(name).StartsWith("example.", StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(name).StartsWith("sample.", StringComparison.OrdinalIgnoreCase);
            if (extension == ".TXT" && Path.GetExtension(Path.GetFileNameWithoutExtension(name)).ToUpperInvariant()
                is ".PNG" or ".JPG" or ".JPEG")
            {
                continue;
            }

            if ((image || example) && entry.SizeBytes <= remaining && (image || entry.SizeBytes <= 65536))
            {
                var file = VerifyFile(root, entry);
                remaining -= entry.SizeBytes;
                var caption = image && captions.TryGetValue(name + ".txt", out var note)
                    ? await File.ReadAllTextAsync(VerifyFile(root, note), cancellationToken).ConfigureAwait(false)
                    : null;
                previews.Add(image
                    ? new(name, Image: await File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false), Caption: caption)
                    : new(name, Example: await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false)));
            }
            else if (IsLaunchName(name) && IsNativeApp(VerifyFile(root, entry)))
            {
                previews.Add(new(name, CanRun: true));
            }
        }

        return previews;
    }

    public async Task RunBuildAsync(
        string checkout, int taskId, TaskDeliveryArtifactSummary summary, string relativePath,
        string focus, Func<Task<bool>>? openFeedback, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(summary);
        var (start, folder) = await PrepareIsolatedLaunchAsync(checkout, taskId, summary, relativePath, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var handle = Guid.NewGuid();
            var trial = relativePath == DeliveryTrial.Executable;
            if (trial)
            {
                start.Environment["DEVAGENTS_TRIAL_LABEL"] += $" · {focus}";
                if (openFeedback is not null)
                {
                    start.Environment["DEVAGENTS_TRIAL"] = handle.ToString("N");
                }
            }

            var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to launch this build.");
            _ = CleanupAfterExitAsync(process, folder, handle, trial ? openFeedback : null);
        }
        catch
        {
            CleanupPreview(folder);
            throw;
        }
    }

    internal static async Task<(ProcessStartInfo Start, DirectoryInfo Folder)> PrepareIsolatedLaunchAsync(
        string checkout, int taskId, TaskDeliveryArtifactSummary summary, string relativePath, CancellationToken cancellationToken)
    {
        var root = await VerifyBundleAsync(checkout, taskId, summary, cancellationToken).ConfigureAwait(false);
        var start = CreateStartInfo(root, summary, relativePath);
        var folder = Directory.CreateTempSubdirectory($"DevAgents-Preview-{taskId}-{summary.BundleId:N}-");
        try
        {
            // Restaging and acknowledgement may remove the entire source bundle while an older preview is open.
            foreach (var entry in summary.Entries!)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Validate paths before copying and hash the bytes actually launched.
                var source = ResolveFile(root, entry);
                var destination = Path.GetFullPath(entry.RelativePath, folder.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(source, destination);
                _ = VerifyFile(folder.FullName, entry);
            }

            _ = await VerifyBundleAsync(checkout, taskId, summary, cancellationToken).ConfigureAwait(false);
            start.FileName = Path.GetFullPath(relativePath, folder.FullName);
            start.WorkingDirectory = Path.GetDirectoryName(start.FileName)!;
            return (start, folder);
        }
        catch
        {
            CleanupPreview(folder);
            throw;
        }
    }

    private static async Task CleanupAfterExitAsync(Process process, DirectoryInfo folder, Guid handle, Func<Task<bool>>? open)
    {
        using var lifetime = new CancellationTokenSource();
        var listener = open is null ? Task.CompletedTask : DeliveryTrial.ListenAsync(handle, open, lifetime.Token);
        using (process)
        {
            try
            {
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                // Leave a potentially running preview alone if its exit cannot be observed.
                return;
            }
            finally
            {
                await lifetime.CancelAsync().ConfigureAwait(false);
                await listener.ConfigureAwait(false);
            }
        }

        CleanupPreview(folder);
    }

    private static void CleanupPreview(DirectoryInfo folder)
    {
        try
        {
            folder.Refresh();
            if (folder.Exists && folder.LinkTarget is null)
            {
                folder.Delete(recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Another process may still hold a file in this temporary copy.
        }
    }

    private static ProcessStartInfo CreateStartInfo(string root, TaskDeliveryArtifactSummary summary, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        var target = summary.Entries?.SingleOrDefault(item => item.RelativePath == relativePath);
        if (target is null || !IsLaunchName(relativePath) || !string.IsNullOrEmpty(summary.StagingWarning)
            || (relativePath.StartsWith(DeliveryTrial.PREFIX, StringComparison.Ordinal) && relativePath != DeliveryTrial.Executable))
        {
            throw new InvalidOperationException("Choose a complete, staged build for this Task.");
        }

        var file = VerifyFile(root, target);
        if (!IsNativeApp(file))
        {
            throw new InvalidOperationException("This build cannot run on the current platform.");
        }

        var start = new ProcessStartInfo(file) { UseShellExecute = false, };
        foreach (var variable in _clearedEnvironmentVariables)
        {
            start.Environment.Remove(variable);
        }

        if (relativePath == DeliveryTrial.Executable)
        {
            start.Environment["DEVAGENTS_TRIAL_LABEL"] = ReadTrial(root, summary);
        }

        return start;
    }

    private static string ReadTrial(string root, TaskDeliveryArtifactSummary summary)
    {
        var inventory = summary.Entries?.SingleOrDefault(e => e.RelativePath == DeliveryTrial.INVENTORY);
        if (inventory is null || inventory.SizeBytes > 1024 * 1024)
        {
            throw new InvalidOperationException("The Debug build inventory is missing or invalid. Rebuild this Task.");
        }

        return DeliveryTrial.Validate(summary, File.ReadAllLines(VerifyFile(root, inventory)));
    }

    private static bool IsLaunchName(string name)
    {
        return OperatingSystem.IsWindows()
            ? name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            : !Path.HasExtension(name);
    }

    private static bool IsNativeApp(string path)
    {
        using var input = File.OpenRead(path);
        Span<byte> magic = stackalloc byte[4];
        if (input.ReadAtLeast(magic, 4, throwOnEndOfStream: false) != 4)
        {
            return false;
        }

        if (OperatingSystem.IsWindows())
        {
            return magic.StartsWith("MZ"u8);
        }

        if ((File.GetUnixFileMode(path) & UnixFileMode.UserExecute) == 0)
        {
            return false;
        }

        return OperatingSystem.IsMacOS()
            ? magic is [0xcf, 0xfa, 0xed, 0xfe,] or [0xca, 0xfe, 0xba, 0xbe,]
            : magic is [0x7f, 0x45, 0x4c, 0x46,];
    }

    private static async Task<string> VerifyBundleAsync(
        string checkout, int taskId, TaskDeliveryArtifactSummary summary, CancellationToken cancellationToken)
    {
        var root = ProjectStoragePaths.TaskDeliveryFilesDirectory(Path.GetFullPath(checkout), taskId);
        if (summary.IsCleaned || summary.BundleId is null || root != summary.StorageDirectory)
        {
            throw new InvalidOperationException("This preview is no longer available.");
        }

        EnsureLocalPath(Path.GetFullPath(checkout), root);
        var manifestPath = ProjectStoragePaths.TaskDeliveryManifestFile(Path.GetFullPath(checkout), taskId);
        var stream = File.OpenRead(manifestPath);
        await using var lifetime = stream.ConfigureAwait(false);
        var current = await JsonSerializer.DeserializeAsync(stream, DeliveryArtifactJsonContext.Default.TaskDeliveryArtifactSummary,
            cancellationToken).ConfigureAwait(false);
        if (current?.BundleId != summary.BundleId || current?.IsCleaned != false
            || current.CandidateSha != (summary.StagedCommitSha ?? summary.CandidateSha))
        {
            throw new InvalidOperationException("The build has changed. Refresh Delivery.");
        }

        return root;
    }

    private static string ResolveFile(string root, TaskDeliveryArtifactEntry entry)
    {
        if (!IsSafeRelativePath(entry.RelativePath) || entry.RelativePath.Contains('\\', StringComparison.Ordinal)
            || entry.RelativePath.Contains(':', StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Invalid delivery path.");
        }

        var path = Path.GetFullPath(entry.RelativePath, root);
        EnsureLocalPath(root, path);
        return path;
    }

    private static string VerifyFile(string root, TaskDeliveryArtifactEntry entry)
    {
        var path = ResolveFile(root, entry);
        if (!File.Exists(path) || new FileInfo(path).Length != entry.SizeBytes || FileDigest(path) != entry.Sha256)
        {
            throw new InvalidOperationException("The staged file is missing or changed. Rebuild this Task.");
        }

        return path;
    }

    private static void EnsureLocalPath(string root, string path)
    {
        for (var current = path; current != root; current = Path.GetDirectoryName(current)!)
        {
            if (string.IsNullOrEmpty(current) || (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidOperationException("Delivery files must stay inside the Task folder.");
            }
        }
    }

    private static string FileDigest(string file)
    {
        using var input = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(input));
    }
}