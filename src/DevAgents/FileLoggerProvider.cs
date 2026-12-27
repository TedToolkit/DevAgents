// -----------------------------------------------------------------------
// <copyright file="FileLoggerProvider.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using DevAgents.Application.Diagnostics;

using Microsoft.Extensions.Logging;

namespace DevAgents;

internal sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _directory;

    private readonly Lock _gate = new();

    private readonly AsyncLocal<ScopeNode?> _currentScope = new();

    private readonly TimeProvider _time;

    public FileLoggerProvider(string directory, TimeProvider? time = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = directory;
        _time = time ?? TimeProvider.System;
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
            var now = _time.GetLocalNow();
            var fileName = $"devagents-{now:yyyyMMdd}.log";
            var path = Path.Combine(_directory, fileName);
            var scopePrefix = FormatScopes();
            var sanitizedMessage = DiagnosticTextSanitizer.Sanitize(message, 8192);
            var line = new StringBuilder()
                .Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture))
                .Append(" [")
                .Append(level.ToString())
                .Append("] ")
                .Append(category);
            if (!string.IsNullOrEmpty(scopePrefix))
            {
                line.Append(" [").Append(scopePrefix).Append(']');
            }

            line.Append(": ").Append(sanitizedMessage);
            if (exception is not null)
            {
                line.AppendLine().Append(DiagnosticTextSanitizer.Sanitize(exception.ToString(), 16_384));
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

    private ScopePop PushScope<TState>(TState state)
        where TState : notnull
    {
        var previous = _currentScope.Value;
        _currentScope.Value = new(state.ToString() ?? "", previous);
        return new(this, previous);
    }

    private string FormatScopes()
    {
        var current = _currentScope.Value;
        if (current is null)
        {
            return "";
        }

        var parts = new List<string>();
        while (current is not null)
        {
            if (!string.IsNullOrWhiteSpace(current.Text))
            {
                parts.Add(DiagnosticTextSanitizer.Sanitize(current.Text, 256));
            }

            current = current.Parent;
        }

        if (parts.Count == 0)
        {
            return "";
        }

        parts.Reverse();
        return string.Join(" | ", parts);
    }

    private void CleanupOldLogs()
    {
        try
        {
            if (!Directory.Exists(_directory))
            {
                return;
            }

            var cutoff = _time.GetUtcNow().AddDays(-7);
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
        public IDisposable BeginScope<TState>(TState state)
            where TState : notnull
        {
            return provider.PushScope(state);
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

    private sealed record ScopeNode(string Text, ScopeNode? Parent);

    private sealed class ScopePop(FileLoggerProvider provider, ScopeNode? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            provider._currentScope.Value = previous;
        }
    }
}