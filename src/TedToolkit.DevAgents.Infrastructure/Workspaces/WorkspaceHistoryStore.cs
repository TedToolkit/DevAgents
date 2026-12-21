// -----------------------------------------------------------------------
// <copyright file="WorkspaceHistoryStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Workspaces;

namespace TedToolkit.DevAgents.Infrastructure.Workspaces;

[Singleton<IWorkspaceHistoryStore>]
public sealed class WorkspaceHistoryStore : IWorkspaceHistoryStore, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1);

    private readonly string _path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DevAgents", "recent-workspaces.json");

    public async Task<IReadOnlyList<RecentWorkspace>> ReadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var paths = await ReadPathsAsync(cancellationToken).ConfigureAwait(false);
            return paths.Select(path =>
            {
                var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
                return new RecentWorkspace(string.IsNullOrEmpty(name) ? path : name, path, Directory.Exists(path));
            }).ToArray();
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task RememberAsync(string path, CancellationToken cancellationToken)
    {
        return ChangeAsync(path, true, cancellationToken);
    }

    public Task ForgetAsync(string path, CancellationToken cancellationToken)
    {
        return ChangeAsync(path, false, cancellationToken);
    }

    public void Dispose()
    {
        _gate.Dispose();
    }

    private async Task<string[]> ReadPathsAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_path))
        {
            return Array.Empty<string>();
        }

        var bytes = await File.ReadAllBytesAsync(_path, cancellationToken).ConfigureAwait(false);
        var paths = JsonSerializer.Deserialize(bytes, WorkspaceHistoryJsonContext.Default.StringArray) ?? Array.Empty<string>();
        return paths.Where(path => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)).ToArray();
    }

    private async Task ChangeAsync(string path, bool remember, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var paths = await ReadPathsAsync(cancellationToken).ConfigureAwait(false);
            var comparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase
                : StringComparer.Ordinal;
            var remaining = paths.Where(item => !comparer.Equals(item, path));
            var updated = remember ? remaining.Prepend(path).Take(20).ToArray() : remaining.ToArray();
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(updated, WorkspaceHistoryJsonContext.Default.StringArray);
                await File.WriteAllBytesAsync(temporary, bytes, cancellationToken).ConfigureAwait(false);
                File.Move(temporary, _path, true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}