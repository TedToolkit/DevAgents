// -----------------------------------------------------------------------
// <copyright file="AiRunDiagnosticStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;

using DevAgents.Application.Diagnostics;
using DevAgents.Infrastructure.Persistence;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Diagnostics;

[Singleton<IAiRunDiagnosticStore>]
public sealed class AiRunDiagnosticStore(
    DiagnosticsStoreOptions options,
    TimeProvider? time = null) : IAiRunDiagnosticStore
{
    private const int RETENTION_DAYS = 7;

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public string RunsDirectory { get; } = Path.Combine(options.DiagnosticsDirectory, "runs");

    public void Write(AiRunDiagnosticRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        try
        {
            var dateFolder = record.StartedAt.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            var path = Path.Combine(RunsDirectory, dateFolder, $"{record.DiagnosticRunId}.json");
            AtomicJsonFile.Write(path, record, DiagnosticsJsonContext.Default.AiRunDiagnosticRecord);
            CleanupOldRunDirectories();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort diagnostics persistence only.
        }
    }

    public IReadOnlyList<StoredAiRunDiagnostic> ReadRecent(Guid? projectStateId, int? objectId, int maxCount)
    {
        if (maxCount <= 0 || !Directory.Exists(RunsDirectory))
        {
            return [];
        }

        var allRecords = new List<StoredAiRunDiagnostic>();
        try
        {
            var dateDirectories = Directory.EnumerateDirectories(RunsDirectory)
                .OrderByDescending(Path.GetFileName, StringComparer.Ordinal);
            var scanLimit = Math.Max(maxCount * 8, 40);

            foreach (var directory in dateDirectories)
            {
                var files = Directory.EnumerateFiles(directory, "*.json")
                    .Select(path => new FileInfo(path))
                    .OrderByDescending(info => info.LastWriteTimeUtc);

                foreach (var file in files)
                {
                    if (allRecords.Count >= scanLimit)
                    {
                        break;
                    }

                    if (TryReadRecord(file.FullName) is { } record)
                    {
                        allRecords.Add(new StoredAiRunDiagnostic(file.FullName, record));
                    }
                }

                if (allRecords.Count >= scanLimit)
                {
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        if (allRecords.Count == 0)
        {
            return [];
        }

        if (projectStateId is null && objectId is null)
        {
            return allRecords
                .OrderByDescending(item => item.Record.StartedAt)
                .Take(maxCount)
                .ToArray();
        }

        var matched = allRecords
            .Where(item => MatchesTarget(item.Record, projectStateId, objectId))
            .OrderByDescending(item => item.Record.StartedAt)
            .Take(maxCount)
            .ToList();

        if (matched.Count < maxCount)
        {
            var seen = matched.Select(item => item.Record.DiagnosticRunId).ToHashSet(StringComparer.Ordinal);
            foreach (var item in allRecords.OrderByDescending(entry => entry.Record.StartedAt))
            {
                if (seen.Add(item.Record.DiagnosticRunId))
                {
                    matched.Add(item);
                    if (matched.Count >= maxCount)
                    {
                        break;
                    }
                }
            }
        }

        return matched;
    }

    private static bool MatchesTarget(AiRunDiagnosticRecord record, Guid? projectStateId, int? objectId)
    {
        if (record.Context is not { } context)
        {
            return false;
        }

        var projectMatches = projectStateId is not { } pid || context.ProjectStateId == pid;
        var objectMatches = objectId is not { } oid || context.ObjectId == oid;
        return projectMatches && objectMatches;
    }

    private static AiRunDiagnosticRecord? TryReadRecord(string path)
    {
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return JsonSerializer.Deserialize(stream, DiagnosticsJsonContext.Default.AiRunDiagnosticRecord);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private void CleanupOldRunDirectories()
    {
        try
        {
            if (!Directory.Exists(RunsDirectory))
            {
                return;
            }

            var cutoff = _time.GetUtcNow().UtcDateTime.Date.AddDays(-RETENTION_DAYS);
            foreach (var directory in Directory.EnumerateDirectories(RunsDirectory))
            {
                var name = Path.GetFileName(directory);
                if (DateTime.TryParseExact(
                        name,
                        "yyyyMMdd",
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None,
                        out var date)
                    && date < cutoff)
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort log rotation only.
        }
    }
}