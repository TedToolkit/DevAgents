// -----------------------------------------------------------------------
// <copyright file="WorkspaceCacheStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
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

    public async Task<CachedProjectObservation?> ReadAsync(string checkout, ProjectRegistration project, Guid credentialId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        var path = LocalPath(checkout);
        var current = await RepositoryLocalProjectStore.ReadAsync<ProjectObservationCache>(path, cancellationToken).ConfigureAwait(false);
        if (current is not null)
        {
            return Matches(current, project, credentialId) ? current.Observation : null;
        }

        var legacyPath = Path.Combine(_directory, $"{project.ProjectStateId:N}.json");
        if (credentialId != project.ConnectionId || !File.Exists(legacyPath))
        {
            return null;
        }

        var bytes = await File.ReadAllBytesAsync(legacyPath, cancellationToken).ConfigureAwait(false);
        var legacy = JsonSerializer.Deserialize(bytes, WorkspaceCacheJsonContext.Default.WorkspaceObservationCache);
        var observation = legacy is { SchemaVersion: 1, Projects: not null, } && legacy.WorkspaceId == project.ProjectStateId
            ? legacy.Projects.FirstOrDefault(item => item.Identity == project.Identity) : null;
        if (observation is not null)
        {
            await WriteAsync(checkout, project, credentialId, observation, cancellationToken).ConfigureAwait(false);
        }

        return observation;
    }

    public async Task WriteAsync(string checkout, ProjectRegistration project, Guid credentialId, CachedProjectObservation observation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(project);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
            var configuration = await RepositoryLocalProjectStore.ReadConfigurationAsync(checkout, cancellationToken).ConfigureAwait(false);
            if (configuration is null || configuration.Removed == true || configuration.Identity != project.Identity
                || configuration.ProjectStateId != project.ProjectStateId || configuration.ConnectionId != project.ConnectionId
                || observation.Identity != project.Identity)
            {
                return;
            }

            var path = LocalPath(checkout);
            var existing = await RepositoryLocalProjectStore.ReadAsync<ProjectObservationCache>(path, cancellationToken)
                .ConfigureAwait(false);
            if (existing is not null && Matches(existing, project, credentialId)
                && existing.Observation.Issues.FinishedAt > observation.Issues.FinishedAt)
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await RepositoryLocalProjectStore.WriteAsync(path,
                new ProjectObservationCache(1, project.ProjectStateId, project.ConnectionId, credentialId, observation), cancellationToken)
                .ConfigureAwait(false);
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

    private static string LocalPath(string checkout)
    {
        return Path.Combine(ProjectStoragePaths.SubdirectoryFor(checkout, "issues"), "observation.json");
    }

    private static bool Matches(ProjectObservationCache cache, ProjectRegistration project, in Guid credentialId)
    {
        return cache.SchemaVersion == 1 && cache.ProjectStateId == project.ProjectStateId && cache.ConnectionId == project.ConnectionId
            && cache.CredentialId == credentialId && cache.Observation is not null && cache.Observation.Identity == project.Identity;
    }

    private sealed record ProjectObservationCache(int SchemaVersion, Guid ProjectStateId, Guid ConnectionId, Guid CredentialId,
        CachedProjectObservation Observation);
}