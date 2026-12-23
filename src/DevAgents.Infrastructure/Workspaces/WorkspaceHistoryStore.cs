// -----------------------------------------------------------------------
// <copyright file="WorkspaceHistoryStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Workspaces;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Workspaces;

[Singleton<IWorkspaceHistoryStore>]
public sealed class WorkspaceHistoryStore : IWorkspaceHistoryStore, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1);

    private readonly string _path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DevAgents", "recent-workspaces.json");

    private string ScopeSettingsPath
    {
        get
        {
            return Path.Combine(Path.GetDirectoryName(_path)!, "workspace-scope-settings.json");
        }
    }

    private static StringComparer PathComparer { get; } = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public async Task<IReadOnlyList<RecentWorkspace>> ReadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = await ReadEntriesAsync(cancellationToken).ConfigureAwait(false);
            return entries.Select(entry =>
            {
                var name = entry.Name ?? Path.GetFileName(Path.TrimEndingDirectorySeparator(entry.Path));
                return new RecentWorkspace(string.IsNullOrEmpty(name) ? entry.Path : name, entry.Path, Directory.Exists(entry.Path));
            }).ToArray();
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task RememberAsync(string path, CancellationToken cancellationToken)
    {
        return ChangeAsync(entries => entries.Any(entry => PathComparer.Equals(entry.Path, path))
            ? entries : [.. entries, new(path),], cancellationToken);
    }

    public Task ForgetAsync(string path, CancellationToken cancellationToken)
    {
        return ChangeAsync(entries => entries.Where(entry => !PathComparer.Equals(entry.Path, path)).ToArray(), cancellationToken);
    }

    public Task RenameAsync(string path, string name, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return ChangeAsync(entries => entries.Select(entry => PathComparer.Equals(entry.Path, path)
            ? entry with { Name = name.Trim(), } : entry).ToArray(), cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, WorkspaceScopeOverrides>> ReadScopeOverridesAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ReadOverridesAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveScopeOverridesAsync(string key, WorkspaceScopeOverrides settings, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var values = await ReadOverridesAsync(cancellationToken).ConfigureAwait(false);
            values[key] = settings;
            var bytes = JsonSerializer.SerializeToUtf8Bytes(values,
                WorkspaceHistoryJsonContext.Default.DictionaryStringWorkspaceScopeOverrides);
            await WriteAsync(ScopeSettingsPath, bytes, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Dictionary<string, WorkspaceScopeOverrides>> ReadOverridesAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(ScopeSettingsPath))
        {
            return [];
        }

        var bytes = await File.ReadAllBytesAsync(ScopeSettingsPath, cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize(bytes, WorkspaceHistoryJsonContext.Default.DictionaryStringWorkspaceScopeOverrides) ?? [];
    }

    public void Dispose()
    {
        _gate.Dispose();
    }

    private async Task<WorkspaceHistoryEntry[]> ReadEntriesAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_path))
        {
            return Array.Empty<WorkspaceHistoryEntry>();
        }

        var bytes = await File.ReadAllBytesAsync(_path, cancellationToken).ConfigureAwait(false);
        using var document = JsonDocument.Parse(bytes);
        if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() == 0)
        {
            return Array.Empty<WorkspaceHistoryEntry>();
        }

        var entries = document.RootElement[0].ValueKind == JsonValueKind.String
            ? (JsonSerializer.Deserialize(bytes, WorkspaceHistoryJsonContext.Default.StringArray) ?? Array.Empty<string>())
                .Select(path => new WorkspaceHistoryEntry(path)).ToArray()
            : JsonSerializer.Deserialize(bytes, WorkspaceHistoryJsonContext.Default.WorkspaceHistoryEntryArray)
                ?? Array.Empty<WorkspaceHistoryEntry>();
        return entries.Where(entry => !string.IsNullOrWhiteSpace(entry.Path) && Path.IsPathFullyQualified(entry.Path))
            .DistinctBy(entry => entry.Path, PathComparer).ToArray();
    }

    private async Task ChangeAsync(Func<WorkspaceHistoryEntry[], WorkspaceHistoryEntry[]> change, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = await ReadEntriesAsync(cancellationToken).ConfigureAwait(false);
            var updated = change(entries);
            if (ReferenceEquals(entries, updated))
            {
                return;
            }

            var bytes = JsonSerializer.SerializeToUtf8Bytes(updated, WorkspaceHistoryJsonContext.Default.WorkspaceHistoryEntryArray);
            await WriteAsync(_path, bytes, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task WriteAsync(string path, byte[] bytes, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, cancellationToken).ConfigureAwait(false);
            File.Move(temporary, path, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}