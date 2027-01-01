// -----------------------------------------------------------------------
// <copyright file="DiagnosticLogReader.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using DevAgents.Application.Diagnostics;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Diagnostics;

[Singleton<IDiagnosticLogReader>]
public sealed class DiagnosticLogReader(
    DiagnosticsStoreOptions options,
    TimeProvider? time = null) : IDiagnosticLogReader
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public string LogsDirectory
    {
        get
        {
            return options.LogsDirectory;
        }
    }

    public IReadOnlyList<string> ReadRecentLines(DateTimeOffset since, int maxLines)
    {
        if (maxLines <= 0 || !Directory.Exists(options.LogsDirectory))
        {
            return [];
        }

        var localNow = _time.GetLocalNow();
        var candidateDates = new[] { localNow.AddDays(-1), localNow, }
            .Select(date => $"devagents-{date:yyyyMMdd}.log")
            .Distinct(StringComparer.Ordinal);

        var collected = new List<string>();
        var includeCurrentEntry = false;

        foreach (var fileName in candidateDates)
        {
            var path = Path.Combine(options.LogsDirectory, fileName);
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                while (reader.ReadLine() is { } line)
                {
                    if (TryParseTimestampPrefix(line, out var entryTime))
                    {
                        includeCurrentEntry = entryTime >= since;
                    }

                    if (includeCurrentEntry)
                    {
                        collected.Add(DiagnosticTextSanitizer.Sanitize(line, 4096));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best-effort log reading only.
            }
        }

        if (collected.Count <= maxLines)
        {
            return collected;
        }

        return collected.Skip(collected.Count - maxLines).ToArray();
    }

    private static bool TryParseTimestampPrefix(string line, out DateTimeOffset timestamp)
    {
        const int prefixLength = 30;
        if (line.Length < prefixLength)
        {
            timestamp = default;
            return false;
        }

        return DateTimeOffset.TryParseExact(
            line.AsSpan(0, prefixLength),
            "yyyy-MM-dd HH:mm:ss.fff zzz",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out timestamp);
    }
}