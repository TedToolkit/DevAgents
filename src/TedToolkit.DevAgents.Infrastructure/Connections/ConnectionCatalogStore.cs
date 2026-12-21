// -----------------------------------------------------------------------
// <copyright file="ConnectionCatalogStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Connections;
using TedToolkit.DevAgents.Infrastructure.Workspaces;

namespace TedToolkit.DevAgents.Infrastructure.Connections;

[Singleton<IConnectionCatalogStore>]
public sealed class ConnectionCatalogStore : IConnectionCatalogStore
{
    private readonly string _path;

    public ConnectionCatalogStore()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevAgents",
            "connections.json"))
    {
    }

    internal ConnectionCatalogStore(string path)
    {
        _path = Path.GetFullPath(path);
    }

    public Task<ConnectionCatalog> ReadAsync(CancellationToken cancellationToken)
    {
        return ReadDocumentAsync(_path, cancellationToken);
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The returned CatalogClaim owns the stream; the failure path disposes it.")]
    public async Task<IConnectionCatalogClaim> ClaimAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var lockPath = _path + ".lock";
        ProjectStoragePaths.RequireOrdinaryFile(_path);
        ProjectStoragePaths.RequireOrdinaryFile(lockPath);
        var claim = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            var catalog = await ReadDocumentAsync(_path, cancellationToken).ConfigureAwait(false);
            return new CatalogClaim(_path, claim, catalog);
        }
        catch
        {
            await claim.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<ConnectionCatalog> ReadDocumentAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ProjectStoragePaths.RequireOrdinaryFile(path);
        try
        {
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            await using var lifetime = stream.ConfigureAwait(false);
            var catalog = await JsonSerializer.DeserializeAsync(stream, ConnectionCatalogJsonContext.Default.ConnectionCatalog,
                cancellationToken).ConfigureAwait(false) ?? throw new InvalidDataException("Connection catalog is empty.");
            ConnectionCatalog.Validate(catalog);
            return catalog;
        }
        catch (FileNotFoundException)
        {
            return ConnectionCatalog.Empty();
        }
        catch (DirectoryNotFoundException)
        {
            return ConnectionCatalog.Empty();
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("Connection catalog is malformed or unsupported.", exception);
        }
    }

    private sealed class CatalogClaim(string path, FileStream claim, ConnectionCatalog catalog) : IConnectionCatalogClaim
    {
        private readonly object _gate = new();

        private Task? _writeTask;

        private Task? _disposeTask;

        public ConnectionCatalog Catalog { get; private set; } = catalog;

        public Task WriteAsync(ConnectionCatalog catalog, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposeTask is not null, this);
                if (_writeTask is { IsCompleted: false, })
                {
                    throw new InvalidOperationException("A Connection catalog write is already active on this claim.");
                }

                _writeTask = WriteCoreAsync(catalog, cancellationToken);
                return _writeTask;
            }
        }

        private async Task WriteCoreAsync(ConnectionCatalog catalog, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(catalog);
            if (catalog.Revision != Catalog.Revision)
            {
                throw new InvalidOperationException("The Connection catalog changed. Reload it and retry.");
            }

            var current = await ReadDocumentAsync(path, cancellationToken).ConfigureAwait(false);
            if (current.Revision != Catalog.Revision || !current.Connections.SequenceEqual(Catalog.Connections)
                || !current.RemovedConnectionIds.SequenceEqual(Catalog.RemovedConnectionIds)
                || !current.RetiredCredentialIds.SequenceEqual(Catalog.RetiredCredentialIds))
            {
                throw new InvalidOperationException("The Connection catalog changed outside the active claim.");
            }

            var replacement = ConnectionCatalog.PrepareReplacement(current, catalog);

            await ProjectStoragePaths.WriteAtomicAsync(path, (stream, token) =>
                JsonSerializer.SerializeAsync(stream, replacement, ConnectionCatalogJsonContext.Default.ConnectionCatalog, token),
                true, cancellationToken).ConfigureAwait(false);
            Catalog = replacement;
        }

        public ValueTask DisposeAsync()
        {
            lock (_gate)
            {
                _disposeTask ??= DisposeCoreAsync(_writeTask);
                return new(_disposeTask);
            }
        }

        private async Task DisposeCoreAsync(Task? writeTask)
        {
            if (writeTask is not null)
            {
                await writeTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }

            await claim.DisposeAsync().ConfigureAwait(false);
        }
    }
}