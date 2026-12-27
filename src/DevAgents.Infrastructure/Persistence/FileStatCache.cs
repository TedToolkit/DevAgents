// -----------------------------------------------------------------------
// <copyright file="FileStatCache.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;

namespace DevAgents.Infrastructure.Persistence;

internal sealed class FileStatCache<T>
{
    private readonly ConcurrentDictionary<string, CachedEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

    private sealed record CachedEntry(long Length, long LastWriteUtcTicks, T Value);

    public bool TryGet(string path, out T value)
    {
        var info = new FileInfo(path);
        if (info.Exists
            && info.LinkTarget is null
            && _entries.TryGetValue(path, out var cached)
            && cached.Length == info.Length
            && cached.LastWriteUtcTicks == info.LastWriteTimeUtc.Ticks)
        {
            value = cached.Value;
            return true;
        }

        value = default!;
        return false;
    }

    public void Set(string path, T value)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.LinkTarget is not null)
        {
            return;
        }

        _entries[path] = new(info.Length, info.LastWriteTimeUtc.Ticks, value);
    }

    public void Invalidate(string path)
    {
        _entries.TryRemove(path, out _);
    }
}