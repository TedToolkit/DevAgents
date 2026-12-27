// -----------------------------------------------------------------------
// <copyright file="DiagnosticSnapshotStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Diagnostics;
using DevAgents.Infrastructure.Persistence;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Diagnostics;

[Singleton<IDiagnosticSnapshotStore>]
public sealed class DiagnosticSnapshotStore(
    DiagnosticsStoreOptions options,
    TimeProvider? time = null) : IDiagnosticSnapshotStore
{
    private const int SNAPSHOT_RETENTION_DAYS = 30;

    private const int MAX_LINKED_FILE_CHARS = 512 * 1024;

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public string DiagnosticsDirectory
    {
        get
        {
            return options.DiagnosticsDirectory;
        }
    }

    public string ApplicationVersion
    {
        get
        {
            return options.ApplicationVersion;
        }
    }

    public DiagnosticSnapshotResult WriteSnapshot(DiagnosticSnapshotWriteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var snapshotsRoot = Path.Combine(options.DiagnosticsDirectory, "snapshots");
        var bundleDirectory = Path.Combine(snapshotsRoot, request.SnapshotId);
        Directory.CreateDirectory(bundleDirectory);

        var summaryPath = Path.Combine(bundleDirectory, "summary.md");
        var snapshotJsonPath = Path.Combine(bundleDirectory, "snapshot.json");
        var recentLogPath = Path.Combine(bundleDirectory, "recent.log");

        File.WriteAllText(summaryPath, request.SummaryMarkdown, Encoding.UTF8);
        File.WriteAllText(recentLogPath, string.Join(Environment.NewLine, request.LogLines), Encoding.UTF8);

        var copiedRuns = new List<DiagnosticSnapshotRunReference>();
        if (request.RecentRuns.Count > 0)
        {
            var runsDir = Path.Combine(bundleDirectory, "runs");
            Directory.CreateDirectory(runsDir);
            foreach (var stored in request.RecentRuns)
            {
                var fileName = Path.GetFileName(stored.FilePath);
                var destination = Path.Combine(runsDir, fileName);
                try
                {
                    if (File.Exists(stored.FilePath))
                    {
                        File.Copy(stored.FilePath, destination, overwrite: true);
                    }
                    else
                    {
                        AtomicJsonFile.Write(destination, stored.Record, DiagnosticsJsonContext.Default.AiRunDiagnosticRecord);
                    }

                    var run = stored.Record;
                    copiedRuns.Add(new DiagnosticSnapshotRunReference(
                        run.DiagnosticRunId,
                        run.StartedAt,
                        run.DurationMs,
                        run.Context?.Source,
                        run.Context?.Stage,
                        run.Context?.Role,
                        run.Runtime?.ToString(),
                        run.ModelId,
                        run.Status,
                        $"runs/{fileName}",
                        run.TokenUsage?.EffectiveTotal));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Continue bundling remaining diagnostic artifacts.
                }
            }
        }

        if (request.LinkedStateFiles.Count > 0)
        {
            var contextDir = Path.Combine(bundleDirectory, "context");
            Directory.CreateDirectory(contextDir);
            foreach (var sourcePath in request.LinkedStateFiles)
            {
                try
                {
                    if (!File.Exists(sourcePath))
                    {
                        continue;
                    }

                    var raw = File.ReadAllText(sourcePath, Encoding.UTF8);
                    var sanitized = DiagnosticTextSanitizer.Sanitize(raw, MAX_LINKED_FILE_CHARS);
                    var destination = Path.Combine(contextDir, Path.GetFileName(sourcePath));
                    File.WriteAllText(destination, sanitized, Encoding.UTF8);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Best-effort state copy only.
                }
            }
        }

        var payload = new DiagnosticSnapshotPayload(
            SchemaVersion: 1,
            SnapshotId: request.SnapshotId,
            CapturedAt: request.CapturedAt,
            ApplicationVersion: options.ApplicationVersion,
            OperatingSystem: Environment.OSVersion.VersionString,
            Category: request.Category,
            UserNote: request.UserNote,
            UiContext: request.UiContext,
            IncludedLogLines: request.LogLines.Count,
            RecentRuns: copiedRuns,
            LinkedStateFiles: request.LinkedStateFiles,
            RecentActivities: request.RecentActivities);

        AtomicJsonFile.Write(snapshotJsonPath, payload, DiagnosticsJsonContext.Default.DiagnosticSnapshotPayload);
        CleanupOldSnapshots(snapshotsRoot);

        return new(
            request.SnapshotId,
            request.CapturedAt,
            bundleDirectory,
            summaryPath,
            snapshotJsonPath,
            request.PromptSnippet,
            request.LogLines.Count,
            copiedRuns.Count,
            request.LinkedStateFiles);
    }

    private void CleanupOldSnapshots(string snapshotsRoot)
    {
        try
        {
            if (!Directory.Exists(snapshotsRoot))
            {
                return;
            }

            var cutoff = _time.GetUtcNow().UtcDateTime.AddDays(-SNAPSHOT_RETENTION_DAYS);
            foreach (var directory in Directory.EnumerateDirectories(snapshotsRoot))
            {
                if (Directory.GetLastWriteTimeUtc(directory) < cutoff)
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup only.
        }
    }
}