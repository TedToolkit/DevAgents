// -----------------------------------------------------------------------
// <copyright file="FileLock.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Infrastructure.Persistence;

internal static class FileLock
{
    internal static async Task<FileStream> AcquireAsync(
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

        DateTimeOffset? deadline = timeout is { } span ? DateTimeOffset.UtcNow.Add(span) : null;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (deadline is null || DateTimeOffset.UtcNow < deadline.Value)
            {
                await Task.Delay(retryDelay, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}