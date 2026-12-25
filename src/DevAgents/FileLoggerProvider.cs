// -----------------------------------------------------------------------
// <copyright file="FileLoggerProvider.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using Microsoft.Extensions.Logging;

namespace DevAgents;

internal sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _directory;

    private readonly Lock _gate = new();

    public FileLoggerProvider(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = directory;
        CleanupOldLogs();
    }

    public ILogger CreateLogger(string categoryName)
    {
        return new FileLogger(this, categoryName);
    }

    public void Dispose()
    {
    }

    private void WriteLine(string category, LogLevel level, string message, Exception? exception)
    {
        try
        {
            var now = DateTimeOffset.Now;
            var fileName = $"devagents-{now:yyyyMMdd}.log";
            var path = Path.Combine(_directory, fileName);
            var line = new StringBuilder()
                .Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture))
                .Append(" [")
                .Append(level.ToString())
                .Append("] ")
                .Append(category)
                .Append(": ")
                .Append(message);
            if (exception is not null)
            {
                line.AppendLine().Append(exception);
            }

            line.AppendLine();
            lock (_gate)
            {
                Directory.CreateDirectory(_directory);
                File.AppendAllText(path, line.ToString(), Encoding.UTF8);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Never allow file logging failures to interrupt application execution.
        }
    }

    private void CleanupOldLogs()
    {
        try
        {
            if (!Directory.Exists(_directory))
            {
                return;
            }

            var cutoff = DateTimeOffset.Now.AddDays(-7);
            foreach (var file in Directory.EnumerateFiles(_directory, "devagents-*.log"))
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff.UtcDateTime)
                {
                    File.Delete(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort log rotation only.
        }
    }

    private sealed class FileLogger(FileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return logLevel >= LogLevel.Information && category.StartsWith("DevAgents", StringComparison.Ordinal);
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            ArgumentNullException.ThrowIfNull(formatter);
            var text = formatter(state, exception);
            if (string.IsNullOrWhiteSpace(text) && exception is null)
            {
                return;
            }

            provider.WriteLine(category, logLevel, text, exception);
        }
    }
}