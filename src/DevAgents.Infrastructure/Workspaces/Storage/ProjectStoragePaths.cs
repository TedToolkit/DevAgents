// -----------------------------------------------------------------------
// <copyright file="ProjectStoragePaths.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Workspaces;

namespace DevAgents.Infrastructure.Workspaces;

internal static class ProjectStoragePaths
{
    internal const string DIRECTORY_NAME = ".devagents";

    internal static string DirectoryFor(string checkout)
    {
        var root = WorkspacePaths.Resolve(checkout, ".");
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException("The project's Git checkout is unavailable.");
        }

        var directory = Path.Combine(root, DIRECTORY_NAME);
        RequireOrdinaryDirectory(directory);
        return directory;
    }

    internal static string SubdirectoryFor(string checkout, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (Path.GetFileName(name) != name || name is "." or "..")
        {
            throw new ArgumentException("Select a single DevAgents storage directory name.", nameof(name));
        }

        var directory = Path.Combine(DirectoryFor(checkout), name);
        RequireOrdinaryDirectory(directory);
        return directory;
    }

    internal static string IssueIndexFile(string checkout)
    {
        return Path.Combine(SubdirectoryFor(checkout, "issues"), "index.json");
    }

    internal static string IssueLegacyStateFile(string checkout)
    {
        return Path.Combine(SubdirectoryFor(checkout, "issues"), "state.json");
    }

    internal static string IssueItemsDirectory(string checkout)
    {
        return Path.Combine(SubdirectoryFor(checkout, "issues"), "items");
    }

    internal static string IssueReviewsDirectory(string checkout)
    {
        return Path.Combine(SubdirectoryFor(checkout, "issues"), "reviews");
    }

    internal static string IssueItemFile(string checkout, int issueId)
    {
        return Path.Combine(IssueItemsDirectory(checkout), FormattableString.Invariant($"issue-{issueId}.json"));
    }

    internal static string IssueReviewFile(string checkout, int reviewId)
    {
        return Path.Combine(IssueReviewsDirectory(checkout), FormattableString.Invariant($"review-{reviewId}.json"));
    }

    internal static string ReviewRoundsDirectory(string checkout)
    {
        return Path.Combine(SubdirectoryFor(checkout, "reviews"), "rounds");
    }

    internal static string ReviewRoundFile(string checkout, int nativePullRequestNumber)
    {
        return Path.Combine(ReviewRoundsDirectory(checkout), FormattableString.Invariant($"pr-{nativePullRequestNumber}.json"));
    }

    internal static string TaskIndexFile(string checkout)
    {
        return Path.Combine(SubdirectoryFor(checkout, "tasks"), "index.json");
    }

    internal static string TaskItemsDirectory(string checkout)
    {
        return Path.Combine(SubdirectoryFor(checkout, "tasks"), "items");
    }

    internal static string TaskArchiveDirectory(string checkout)
    {
        return Path.Combine(SubdirectoryFor(checkout, "tasks"), "archive");
    }

    internal static string TaskPreparationsDirectory(string checkout)
    {
        return Path.Combine(SubdirectoryFor(checkout, "tasks"), "preparations");
    }

    internal static string TaskItemFile(string checkout, int taskId)
    {
        return Path.Combine(TaskItemsDirectory(checkout), FormattableString.Invariant($"task-{taskId}.json"));
    }

    internal static string TaskArchiveItemFile(string checkout, int taskId)
    {
        return Path.Combine(TaskArchiveDirectory(checkout), FormattableString.Invariant($"task-{taskId}.json"));
    }

    internal static string TaskPreparationFile(string checkout, in Guid preparationId)
    {
        return Path.Combine(TaskPreparationsDirectory(checkout), FormattableString.Invariant($"prep-{preparationId:N}.json"));
    }

    internal static string CommitLockFile(string directory)
    {
        return Path.Combine(directory, "commit.lock");
    }

    internal static string TaskStateFile(string checkout)
    {
        return Path.Combine(SubdirectoryFor(checkout, "tasks"), "state.json");
    }

    internal static string TaskPreviewFile(string checkout)
    {
        return Path.Combine(SubdirectoryFor(checkout, "tasks"), "preview.json");
    }

    internal static string DeliveriesDirectory(string checkout)
    {
        return SubdirectoryFor(checkout, "deliveries");
    }

    internal static string TaskDeliveryDirectory(string checkout, int taskId)
    {
        return Path.Combine(DeliveriesDirectory(checkout), FormattableString.Invariant($"task-{taskId}"));
    }

    internal static string TaskDeliveryFilesDirectory(string checkout, int taskId)
    {
        return Path.Combine(TaskDeliveryDirectory(checkout, taskId), "files");
    }

    internal static string TaskDeliveryManifestFile(string checkout, int taskId)
    {
        return Path.Combine(TaskDeliveryDirectory(checkout, taskId), "manifest.json");
    }

    internal static string TaskDeliveryPatchFile(string checkout, int taskId)
    {
        return Path.Combine(TaskDeliveryDirectory(checkout, taskId), "diff.patch");
    }

    internal static string TaskDeliveryTempDirectory(string checkout, int taskId)
    {
        return Path.Combine(DeliveriesDirectory(checkout), FormattableString.Invariant($"tmp-task-{taskId}"));
    }

    internal static string ConversationStateFile(string checkout)
    {
        return Path.Combine(SubdirectoryFor(checkout, "conversations"), "state.json");
    }

    internal static string IssueObservationFile(string checkout)
    {
        return Path.Combine(SubdirectoryFor(checkout, "issues"), "observation.json");
    }

    internal static async Task<string> InitializeAsync(string checkout, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = DirectoryFor(checkout);
        Directory.CreateDirectory(directory);
        RequireOrdinaryDirectory(directory);
        var ignore = Path.Combine(directory, ".gitignore");
        RequireOrdinaryFile(ignore);
        if (!File.Exists(ignore))
        {
            try
            {
                await WriteAtomicAsync(ignore, "*\n"u8.ToArray(), false, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException) when (File.Exists(ignore))
            {
                // Another initializer created the ignore file.
            }
        }

        RequireOrdinaryFile(ignore);
        var contents = await File.ReadAllBytesAsync(ignore, cancellationToken).ConfigureAwait(false);
        if (contents.AsSpan().SequenceEqual("*"u8) || contents.AsSpan().SequenceEqual("*\n"u8)
            || contents.AsSpan().SequenceEqual("*\r\n"u8))
        {
            return directory;
        }

        throw new InvalidDataException("The existing .devagents/.gitignore must ignore all managed content.");
    }

    internal static Task WriteAtomicAsync(string path, ReadOnlyMemory<byte> content, bool overwrite,
        in CancellationToken cancellationToken)
    {
        return WriteAtomicAsync(path, (stream, token) => stream.WriteAsync(content, token).AsTask(), overwrite, cancellationToken);
    }

    internal static async Task WriteAtomicAsync(string path, Func<Stream, CancellationToken, Task> write, bool overwrite,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);
        RequireOrdinaryFile(path);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough);
            await using (stream.ConfigureAwait(false))
            {
                await write(stream, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            await MoveFileAtomicAsync(temporary, path, overwrite, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    private static async Task MoveFileAtomicAsync(string temporary, string path, bool overwrite,
        CancellationToken cancellationToken)
    {
        const int maxAttempts = 5;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temporary, path, overwrite);
                return;
            }
            catch (Exception ex) when (overwrite
                && attempt < maxAttempts
                && ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(20 * attempt, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    internal static void RequireOrdinaryFile(string path)
    {
        if (new FileInfo(path).LinkTarget is null && !Directory.Exists(path))
        {
            return;
        }

        throw new InvalidDataException("DevAgents project data must use ordinary files.");
    }

    internal static void RequireOrdinaryDirectory(string path)
    {
        if (new DirectoryInfo(path).LinkTarget is null && !File.Exists(path))
        {
            return;
        }

        throw new InvalidDataException("DevAgents project storage must use ordinary directories.");
    }
}