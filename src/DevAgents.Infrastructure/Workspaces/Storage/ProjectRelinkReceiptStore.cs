// -----------------------------------------------------------------------
// <copyright file="ProjectRelinkReceiptStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Workspaces;

using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Workspaces;

[Singleton]
public sealed class ProjectRelinkReceiptStore
{
    private readonly string _directory;

    private readonly FileLockOptions _fileLockOptions;

    public ProjectRelinkReceiptStore(IOptions<FileLockOptions>? fileLockOptions = null)
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevAgents", "relinks"),
            fileLockOptions?.Value)
    {
    }

    internal ProjectRelinkReceiptStore(string directory, FileLockOptions? fileLockOptions = null)
    {
        _directory = Path.GetFullPath(directory);
        _fileLockOptions = fileLockOptions ?? new();
    }

    internal async Task<IAsyncDisposable> ClaimAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "projects.lock");
        ProjectStoragePaths.RequireOrdinaryFile(path);
        var deadline = DateTimeOffset.UtcNow.Add(_fileLockOptions.LockTimeout);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(_fileLockOptions.ProjectStoreRetryDelay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    internal async Task<RelinkReceipt> BeginAsync(string source, string destination, ProjectRegistration registration,
        CancellationToken cancellationToken)
    {
        var receipt = new RelinkReceipt(Guid.NewGuid(), WorkspacePaths.Resolve(source, "."), WorkspacePaths.Resolve(destination, "."),
            registration);
        Validate(receipt);
        Directory.CreateDirectory(_directory);
        await RepositoryLocalProjectStore.WriteAsync(PathFor(receipt.Id), receipt, cancellationToken).ConfigureAwait(false);
        return receipt;
    }

    internal async Task<IReadOnlyList<RelinkReceipt>> ReadAsync(CancellationToken cancellationToken)
    {
        if (!Directory.Exists(_directory))
        {
            return [];
        }

        var receipts = new List<RelinkReceipt>();
        foreach (var file in Directory.EnumerateFiles(_directory, "*.json"))
        {
            var receipt = await RepositoryLocalProjectStore.ReadAsync<RelinkReceipt>(file, cancellationToken).ConfigureAwait(false);
            if (receipt is null)
            {
                continue;
            }

            Validate(receipt);
            if (PathFor(receipt.Id) != file)
            {
                throw new InvalidDataException("The application relink receipt has an unexpected identity.");
            }

            receipts.Add(receipt);
        }

        return receipts;
    }

    internal void Complete(RelinkReceipt receipt)
    {
        var path = PathFor(receipt.Id);
        ProjectStoragePaths.RequireOrdinaryFile(path);
        File.Delete(path);
    }

    private string PathFor(in Guid id)
    {
        return Path.Combine(_directory, $"{id:N}.json");
    }

    private static void Validate(RelinkReceipt receipt)
    {
        if (receipt.Id != Guid.Empty && receipt.Project is not null && receipt.Project.ProjectStateId != Guid.Empty
            && Path.IsPathFullyQualified(receipt.Source) && Path.IsPathFullyQualified(receipt.Destination)
            && Path.GetRelativePath(receipt.Source, receipt.Destination) != ".")
        {
            return;
        }

        throw new InvalidDataException("The application relink receipt is invalid.");
    }

    internal sealed record RelinkReceipt(Guid Id, string Source, string Destination, ProjectRegistration Project);
}