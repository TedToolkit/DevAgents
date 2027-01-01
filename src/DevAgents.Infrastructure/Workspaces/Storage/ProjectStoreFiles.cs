// -----------------------------------------------------------------------
// <copyright file="ProjectStoreFiles.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using DevAgents.Infrastructure.Persistence;

namespace DevAgents.Infrastructure.Workspaces;

internal static class ProjectStoreFiles
{
    internal static Task<Stream> AcquireExclusiveAsync(string path, in TimeSpan retryDelay, in CancellationToken cancellationToken)
    {
        return FileLock.AcquireAsync(path, null, retryDelay, cancellationToken, ProjectStoragePaths.RequireOrdinaryFile);
    }

    internal static async Task<Stream> AcquireSharedCommitAsync(string directory, TimeSpan retryDelay,
        CancellationToken cancellationToken)
    {
        var path = ProjectStoragePaths.CommitLockFile(directory);
        ProjectStoragePaths.RequireOrdinaryFile(path);
        var backoff = FileLock.InitialBackoff(retryDelay);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(path))
            {
                return Stream.Null;
            }

            try
            {
                return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            }
            catch (FileNotFoundException)
            {
                return Stream.Null;
            }
            catch (DirectoryNotFoundException)
            {
                return Stream.Null;
            }
            catch (IOException)
            {
                await Task.Delay(backoff, cancellationToken).ConfigureAwait(false);
                backoff = FileLock.NextBackoff(backoff, retryDelay);
            }
        }
    }

    internal static async Task<T> ReadJsonAsync<T>(string path, JsonTypeInfo<T> typeInfo, string emptyMessage,
        CancellationToken cancellationToken)
        where T : class
    {
        ProjectStoragePaths.RequireOrdinaryFile(path);
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        await using var lifetime = stream.ConfigureAwait(false);
        return await JsonSerializer.DeserializeAsync(stream, typeInfo, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException(emptyMessage);
    }

    internal static async Task WriteIndexAsync<T>(string path, T index, JsonTypeInfo<T> typeInfo, FileStatCache<T> cache,
        CancellationToken cancellationToken)
        where T : class
    {
        await ProjectStoragePaths.WriteAtomicAsync(path, (stream, token) => JsonSerializer.SerializeAsync(stream, index, typeInfo, token),
            true, cancellationToken).ConfigureAwait(false);
        cache.Set(path, index);
    }
}