// -----------------------------------------------------------------------
// <copyright file="WorkspaceCacheStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Workspaces;

namespace TedToolkit.DevAgents.Infrastructure.Workspaces;

[Singleton<IWorkspaceCacheStore>]
public sealed class WorkspaceCacheStore : IWorkspaceCacheStore, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1);

    private readonly string _directory;

    public WorkspaceCacheStore()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DevAgents", "workspace-cache"))
    {
    }

    internal WorkspaceCacheStore(string directory)
    {
        _directory = directory;
    }

    public async Task<WorkspaceObservationCache?> ReadAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        if (workspaceId == Guid.Empty)
        {
            return null;
        }

        var path = FilePath(workspaceId);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            var cache = JsonSerializer.Deserialize(bytes, WorkspaceCacheJsonContext.Default.WorkspaceObservationCache);
            return cache is { SchemaVersion: 1, Projects: not null, } && cache.WorkspaceId == workspaceId ? cache : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public async Task WriteAsync(WorkspaceObservationCache cache, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cache);
        if (cache.WorkspaceId == Guid.Empty)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_directory);
            var path = FilePath(cache.WorkspaceId);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(cache, WorkspaceCacheJsonContext.Default.WorkspaceObservationCache);
                await File.WriteAllBytesAsync(temporary, bytes, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temporary, path, true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        finally
        {
            try
            {
                _gate.Release();
            }
            catch (ObjectDisposedException)
            {
                // Store disposed while background write was unwinding.
            }
        }
    }

    public void Dispose()
    {
        _gate.Dispose();
    }

    private string FilePath(in Guid workspaceId)
    {
        return Path.Combine(_directory, $"{workspaceId:N}.json");
    }
}