// -----------------------------------------------------------------------
// <copyright file="FileTaskRepository.Preview.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Infrastructure.Workspaces;

namespace DevAgents.Infrastructure.Tasks;

public sealed partial class FileTaskRepository
{
    public async Task<TaskProjectView> ReadPreviewAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken)
    {
        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            return await ReadPreviewFileAsync(ProjectStoragePaths.TaskPreviewFile(checkout), projectStateId, project, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException or IOException or UnauthorizedAccessException)
        {
            // Admitted Tasks and Issue data remain available if the optional preview file cannot be read.
            return new([], [], [], []);
        }
    }

    public async Task<TResult> UpdatePreviewAsync<TResult>(Guid projectStateId, RepositoryIdentity project, string checkout,
        Func<TaskProjectView, (TaskProjectView View, TResult Result)> update, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(update);
        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);
        var path = ProjectStoragePaths.TaskPreviewFile(checkout);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        ProjectStoragePaths.RequireOrdinaryFile(path + ".lock");
        var claim = await AcquireAsync(path + ".lock", cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        var previous = await ReadPreviewFileAsync(path, projectStateId, project, cancellationToken).ConfigureAwait(false);
        var (next, result) = update(previous);
        if (!ReferenceEquals(next, previous))
        {
            await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, projectStateId, project, cancellationToken)
                .ConfigureAwait(false);
            var document = new PreviewDocument(projectStateId, project, next);
            await ProjectStoragePaths.WriteAtomicAsync(path,
                (stream, token) => JsonSerializer.SerializeAsync(stream, document, TaskProjectJsonContext.Default.PreviewDocument, token),
                true, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    private static async Task<TaskProjectView> ReadPreviewFileAsync(string path, Guid projectStateId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        ProjectStoragePaths.RequireOrdinaryFile(path);
        if (!File.Exists(path))
        {
            return new([], [], [], []);
        }

        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        await using var lifetime = stream.ConfigureAwait(false);
        var document = await JsonSerializer.DeserializeAsync(stream, TaskProjectJsonContext.Default.PreviewDocument, cancellationToken)
            .ConfigureAwait(false);
        if (document?.ProjectStateId != projectStateId || document.Project != project
            || document.View is not { Tasks: not null, Preparations: not null, IssueSnapshots: not null, Inventories: not null, }
            || document.View.Tasks.Any(item => item is not { IsSample: true, Task: { Id: < 0, Revisions.Count: > 0, }, })
            || document.View.Tasks.Select(item => item.Task.Id).Distinct().Count() != document.View.Tasks.Count
            || document.View.Preparations.Any(item => item is not { IsSample: true, }))
        {
            throw new InvalidDataException("Task preview state does not match the local Project.");
        }

        return document.View;
    }

    internal sealed record PreviewDocument(Guid ProjectStateId, RepositoryIdentity Project, TaskProjectView View);
}