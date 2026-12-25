// -----------------------------------------------------------------------
// <copyright file="ManagedProjectStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Issues;
using DevAgents.Application.Workspaces;
using DevAgents.Infrastructure.Workspaces;

using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Issues;

[Singleton<IManagedProjectStore>]
public sealed class ManagedProjectStore(IOptions<FileLockOptions>? fileLockOptions = null) : IManagedProjectStore
{
    private readonly FileLockOptions _fileLockOptions = fileLockOptions?.Value ?? new();

    public async Task<ManagedProjectData> ReadAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken)
    {
        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        var path = Path.Combine(ProjectStoragePaths.SubdirectoryFor(checkout, "issues"), "state.json");
        return await ReadAsync(path, projectStateId, project, cancellationToken).ConfigureAwait(false);
    }

    public bool AreEquivalent(ManagedProjectData left, ManagedProjectData right)
    {
        return ReferenceEquals(left, right) || Serialize(left).AsSpan().SequenceEqual(Serialize(right));
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The returned claim owns the lock stream.")]
    public async Task<IManagedProjectClaim> ClaimAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken)
    {
        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);
        var directory = ProjectStoragePaths.SubdirectoryFor(checkout, "issues");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "state.json");
        ProjectStoragePaths.RequireOrdinaryFile(path);
        ProjectStoragePaths.RequireOrdinaryFile(path + ".lock");
        var claim = await AcquireAsync(path + ".lock", _fileLockOptions.ProjectStoreRetryDelay, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, projectStateId, project, cancellationToken)
                .ConfigureAwait(false);
            return new ProjectClaim(path, claim,
                await ReadAsync(path, projectStateId, project, cancellationToken).ConfigureAwait(false), checkout);
        }
        catch
        {
            await claim.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<FileStream> AcquireAsync(string path, TimeSpan retryDelay, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException)
            {
                await Task.Delay(retryDelay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static async Task<ManagedProjectData> ReadAsync(string path, Guid projectStateId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        ProjectStoragePaths.RequireOrdinaryFile(path);
        if (!File.Exists(path))
        {
            return ManagedProjectData.Empty(projectStateId, project);
        }

        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
            4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var lifetime = stream.ConfigureAwait(false);
        var state = await JsonSerializer.DeserializeAsync(stream, ManagedProjectJsonContext.Default.ManagedProjectData,
            cancellationToken).ConfigureAwait(false) ?? throw new InvalidDataException("Managed Project object state is empty.");
        state.Validate(projectStateId, project);
        return state;
    }

    private sealed class ProjectClaim(string path, FileStream claim, ManagedProjectData data, string checkout) : IManagedProjectClaim
    {
        public ManagedProjectData Data { get; private set; } = data;

        public async Task WriteAsync(ManagedProjectData data, CancellationToken cancellationToken)
        {
            await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
            await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, Data.ProjectStateId, Data.Project, cancellationToken)
                .ConfigureAwait(false);
            if (data.Revision != Data.Revision)
            {
                throw new InvalidOperationException("Managed Project state changed. Reopen the Project and retry.");
            }

            data.Validate(Data.ProjectStateId, Data.Project);
            data.ValidateTransition(Data);
            var current = await ReadAsync(path, Data.ProjectStateId, Data.Project, cancellationToken).ConfigureAwait(false);
            var currentBytes = Serialize(current);
            if (current.Revision != Data.Revision || !currentBytes.AsSpan().SequenceEqual(Serialize(Data)))
            {
                throw new InvalidOperationException("Managed Project state changed outside its operation claim.");
            }

            var bytes = Serialize(data);
            if (bytes.AsSpan().SequenceEqual(currentBytes))
            {
                return;
            }

            var replacement = data with { Revision = checked(data.Revision + 1), };
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            var moved = false;
            try
            {
                var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096,
                    FileOptions.Asynchronous | FileOptions.WriteThrough);
                await using (stream.ConfigureAwait(false))
                {
                    await JsonSerializer.SerializeAsync(stream, replacement, ManagedProjectJsonContext.Default.ManagedProjectData,
                        cancellationToken).ConfigureAwait(false);
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temporary, path, true);
                moved = true;
                Data = replacement;
            }
            finally
            {
                if (!moved)
                {
                    File.Delete(temporary);
                }
            }
        }

        public ValueTask DisposeAsync()
        {
            return claim.DisposeAsync();
        }
    }

    private static byte[] Serialize(ManagedProjectData data)
    {
        return JsonSerializer.SerializeToUtf8Bytes(data, ManagedProjectJsonContext.Default.ManagedProjectData);
    }
}