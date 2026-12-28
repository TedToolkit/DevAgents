// -----------------------------------------------------------------------
// <copyright file="FileReviewRoundRepository.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Reviews;
using DevAgents.Infrastructure.Workspaces;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Reviews;

[Singleton<IReviewRoundRepository>]
public sealed class FileReviewRoundRepository : IReviewRoundRepository
{
    public async Task<ReviewWorkspaceState?> ReadAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int nativePullRequestNumber,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);
        cancellationToken.ThrowIfCancellationRequested();

        var file = ProjectStoragePaths.ReviewRoundFile(checkout, nativePullRequestNumber);
        if (!File.Exists(file))
        {
            return null;
        }

        ProjectStoragePaths.RequireOrdinaryFile(file);
        var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
        await using (stream.ConfigureAwait(false))
        {
            return await JsonSerializer.DeserializeAsync(
                stream, ReviewStorageJsonContext.Default.ReviewWorkspaceState, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task SaveAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        ReviewWorkspaceState state,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);
        ArgumentNullException.ThrowIfNull(state);
        cancellationToken.ThrowIfCancellationRequested();

        _ = await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);
        var directory = ProjectStoragePaths.ReviewRoundsDirectory(checkout);
        Directory.CreateDirectory(directory);
        ProjectStoragePaths.RequireOrdinaryDirectory(directory);

        var file = ProjectStoragePaths.ReviewRoundFile(checkout, state.NativePullRequestNumber);
        await ProjectStoragePaths.WriteAtomicAsync(
            file,
            async (stream, token) => await JsonSerializer.SerializeAsync(
                stream, state, ReviewStorageJsonContext.Default.ReviewWorkspaceState, token).ConfigureAwait(false),
            overwrite: true,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ReviewWorkspaceState>> ListProjectStatesAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);
        cancellationToken.ThrowIfCancellationRequested();

        var directory = ProjectStoragePaths.ReviewRoundsDirectory(checkout);
        if (!Directory.Exists(directory))
        {
            return [];
        }

        ProjectStoragePaths.RequireOrdinaryDirectory(directory);
        var files = Directory.EnumerateFiles(directory, "pr-*.json", SearchOption.TopDirectoryOnly).ToArray();
        if (files.Length == 0)
        {
            return [];
        }

        var states = new List<ReviewWorkspaceState>(files.Length);
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ProjectStoragePaths.RequireOrdinaryFile(file);
            var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
            await using (stream.ConfigureAwait(false))
            {
                var state = await JsonSerializer.DeserializeAsync(
                    stream, ReviewStorageJsonContext.Default.ReviewWorkspaceState, cancellationToken).ConfigureAwait(false);
                if (state is not null)
                {
                    states.Add(state);
                }
            }
        }

        return states;
    }
}