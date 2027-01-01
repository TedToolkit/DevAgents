// -----------------------------------------------------------------------
// <copyright file="ProjectShardStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using DevAgents.Infrastructure.Persistence;

namespace DevAgents.Infrastructure.Workspaces;

internal sealed class ProjectShardStore<TKey, T>
    where TKey : notnull
    where T : class
{
    private readonly FileStatCache<T> _cache = new();

    private readonly JsonTypeInfo<T> _typeInfo;

    private readonly Func<T, TKey> _getId;

    private readonly Func<string, TKey, string> _pathFor;

    private readonly string _recordName;

    private readonly string _emptyMessage;

    private readonly Func<TKey, string> _formatId;

    public ProjectShardStore(JsonTypeInfo<T> typeInfo, Func<T, TKey> getId, Func<string, TKey, string> pathFor,
        string recordName, Func<TKey, string> formatId)
    {
        _typeInfo = typeInfo;
        _getId = getId;
        _pathFor = pathFor;
        _recordName = recordName;
        _emptyMessage = $"{recordName} record is empty.";
        _formatId = formatId;
    }

    public async Task<T[]> ReadAllAsync(string checkout, IReadOnlyList<TKey> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return Array.Empty<T>();
        }

        var items = new T[ids.Count];
        var options = new ParallelOptions()
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 6, 16),
        };
        await Parallel.ForEachAsync(Enumerable.Range(0, ids.Count), options, async (i, token) =>
            items[i] = await ReadAsync(checkout, ids[i], token).ConfigureAwait(false)).ConfigureAwait(false);
        return items;
    }

    public async Task<T> ReadAsync(string checkout, TKey id, CancellationToken cancellationToken, bool useCache = true)
    {
        var path = _pathFor(checkout, id);
        if (!File.Exists(path))
        {
            _cache.Invalidate(path);
            throw new InvalidDataException($"{_recordName} {_formatId(id)} file is missing.");
        }

        ProjectStoragePaths.RequireOrdinaryFile(path);
        if (useCache && _cache.TryGet(path, out var cached))
        {
            return cached;
        }

        var item = await ProjectStoreFiles.ReadJsonAsync(path, _typeInfo, _emptyMessage, cancellationToken)
            .ConfigureAwait(false);
        if (!EqualityComparer<TKey>.Default.Equals(_getId(item), id))
        {
            _cache.Invalidate(path);
            throw new InvalidDataException($"{_recordName} {_formatId(id)} identity mismatch.");
        }

        if (!useCache)
        {
            return item;
        }

        _cache.Set(path, item);
        return item;
    }

    public async Task WriteChangesAsync(string checkout, IReadOnlyList<T>? previous, IReadOnlyList<T> next,
        CancellationToken cancellationToken)
    {
        var existing = previous?.ToDictionary(_getId);
        foreach (var item in next)
        {
            var id = _getId(item);
            await WriteIfChangedAsync(_pathFor(checkout, id), existing?.GetValueOrDefault(id), item, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public async Task WriteIfChangedAsync(string path, T? previous, T item, CancellationToken cancellationToken)
    {
        if (ReferenceEquals(previous, item) && File.Exists(path))
        {
            return;
        }

        var bytes = JsonSerializer.SerializeToUtf8Bytes(item, _typeInfo);
        if (previous is not null && File.Exists(path)
            && JsonSerializer.SerializeToUtf8Bytes(previous, _typeInfo).AsSpan().SequenceEqual(bytes))
        {
            return;
        }

        await ProjectStoragePaths.WriteAtomicAsync(path, bytes, true, cancellationToken).ConfigureAwait(false);
        _cache.Set(path, item);
    }

    public void Invalidate(string path)
    {
        _cache.Invalidate(path);
    }
}