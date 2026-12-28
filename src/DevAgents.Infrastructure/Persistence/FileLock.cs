// -----------------------------------------------------------------------
// <copyright file="FileLock.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace DevAgents.Infrastructure.Persistence;

internal static class FileLock
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> _inProcessGates = new(
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The returned LockedFileStream owns and disposes the inner FileStream.")]
    internal static async Task<Stream> AcquireAsync(
        string lockPath,
        TimeSpan? timeout,
        TimeSpan retryDelay,
        CancellationToken cancellationToken,
        Action<string>? validatePath = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (validatePath is not null)
        {
            validatePath(lockPath);
        }
        else if (new FileInfo(lockPath).LinkTarget is not null || Directory.Exists(lockPath))
        {
            throw new InvalidDataException("Lock paths must be ordinary files.");
        }

        var normalized = Path.GetFullPath(lockPath);
        var gate = _inProcessGates.GetOrAdd(normalized, static _ => new(1, 1));
        DateTimeOffset? deadline = timeout is { } span ? DateTimeOffset.UtcNow.Add(span) : null;

        if (deadline is { } limit)
        {
            var remaining = limit - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero || !await gate.WaitAsync(remaining, cancellationToken).ConfigureAwait(false))
            {
                throw new IOException($"Timed out waiting for lock '{lockPath}'.");
            }
        }
        else
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            var backoff = InitialBackoff(retryDelay);
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var stream = new FileStream(normalized, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    return new LockedFileStream(stream, gate);
                }
                catch (IOException) when (deadline is null || DateTimeOffset.UtcNow < deadline.Value)
                {
                    await Task.Delay(backoff, cancellationToken).ConfigureAwait(false);
                    backoff = NextBackoff(backoff, retryDelay);
                }
            }
        }
        catch
        {
            gate.Release();
            throw;
        }
    }

    internal static TimeSpan InitialBackoff(in TimeSpan maxDelay)
    {
        var initial = TimeSpan.FromMilliseconds(10);
        return maxDelay > TimeSpan.Zero && maxDelay < initial ? maxDelay : initial;
    }

    internal static TimeSpan NextBackoff(in TimeSpan current, in TimeSpan maxDelay)
    {
        if (maxDelay <= TimeSpan.Zero)
        {
            return current;
        }

        var doubled = TimeSpan.FromTicks(current.Ticks * 2);
        return doubled <= maxDelay ? doubled : maxDelay;
    }
}