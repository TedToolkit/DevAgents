// -----------------------------------------------------------------------
// <copyright file="WorkspaceCacheStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Workspaces;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Workspaces;

[Singleton<IWorkspaceCacheStore>]
public sealed class WorkspaceCacheStore : IWorkspaceCacheStore, IDisposable
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new(
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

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

    public async Task<CachedProjectObservation?> ReadStartupPreviewAsync(string checkout, ProjectRegistration project, Guid credentialId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        var configuration = await RepositoryLocalProjectStore.ReadConfigurationAsync(checkout, cancellationToken).ConfigureAwait(false);
        if (configuration?.IsActive() != true || !configuration.Matches(project)
            || configuration.ConnectionId != project.ConnectionId || configuration.ExpectedAccountId != project.ConnectionAccountId)
        {
            return null;
        }

        var current = await RepositoryLocalProjectStore.ReadAsync<ProjectObservationCache>(
            ProjectStoragePaths.IssueObservationFile(checkout), cancellationToken).ConfigureAwait(false);
        return current is not null && Matches(current, project, credentialId) ? current.Observation : null;
    }

    public async Task<CachedProjectObservation?> ReadAsync(string checkout, ProjectRegistration project, Guid credentialId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        var path = ProjectStoragePaths.IssueObservationFile(checkout);
        var current = await RepositoryLocalProjectStore.ReadAsync<ProjectObservationCache>(path, cancellationToken).ConfigureAwait(false);
        if (current is not null)
        {
            return Matches(current, project, credentialId) ? current.Observation : null;
        }

        var legacyPath = Path.Combine(_directory, $"{project.ProjectStateId:N}.json");
        if (!File.Exists(legacyPath))
        {
            return null;
        }

        var bytes = await File.ReadAllBytesAsync(legacyPath, cancellationToken).ConfigureAwait(false);
        var legacy = JsonSerializer.Deserialize(bytes, WorkspaceCacheJsonContext.Default.WorkspaceObservationCache);
        var observation = legacy is { SchemaVersion: 1, Projects: not null, } && legacy.WorkspaceId == project.ProjectStateId
            ? legacy.Projects.FirstOrDefault(item => item.Identity == project.Identity && item.CredentialId == credentialId) : null;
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
        var key = WorkspacePaths.Resolve(checkout, ".");
        var gate = _gates.GetOrAdd(key, static _ => new(1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
            var configuration = await RepositoryLocalProjectStore.ReadConfigurationAsync(checkout, cancellationToken).ConfigureAwait(false);
            if (configuration?.IsActive() != true || !configuration.Matches(project)
                || configuration.ConnectionId != project.ConnectionId || configuration.ExpectedAccountId != project.ConnectionAccountId
                || observation.Identity != project.Identity)
            {
                return;
            }

            var path = ProjectStoragePaths.IssueObservationFile(checkout);
            var existing = await RepositoryLocalProjectStore.ReadAsync<ProjectObservationCache>(path, cancellationToken)
                .ConfigureAwait(false);
            if (existing is not null && Matches(existing, project, credentialId))
            {
                if (existing.Observation.Issues.FinishedAt > observation.Issues.FinishedAt)
                {
                    return;
                }

                if (observation.Issues.State == IssueSyncState.Pending && existing.Observation.Issues.FinishedAt is not null)
                {
                    observation = existing.Observation with
                    {
                        Presentation = observation.Presentation,
                        Setup = observation.Setup ?? existing.Observation.Setup,
                        Reviews = observation.Reviews is { State: IssueSyncState.Fresh, }
                            ? observation.Reviews
                            : existing.Observation.Reviews ?? observation.Reviews,
                    };
                }
                else if (observation.Reviews is null or { State: IssueSyncState.Pending, FinishedAt: null, }
                    && existing.Observation.Reviews?.FinishedAt is not null)
                {
                    observation = observation with
                    {
                        Reviews = existing.Observation.Reviews,
                    };
                }
            }

            await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await RepositoryLocalProjectStore.WriteAsync(path,
                new ProjectObservationCache(1, project.ProjectStateId, project.ConnectionId, credentialId, observation), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            try
            {
                gate.Release();
            }
            catch (ObjectDisposedException)
            {
                // Store disposed while background write was unwinding.
            }
        }
    }

    public void Dispose()
    {
        foreach (var gate in _gates.Values)
        {
            gate.Dispose();
        }
    }

    private static bool Matches(ProjectObservationCache cache, ProjectRegistration project, in Guid credentialId)
    {
        return cache.SchemaVersion == 1 && cache.ProjectStateId == project.ProjectStateId && cache.ConnectionId == project.ConnectionId
            && cache.CredentialId == credentialId && cache.Observation is not null && cache.Observation.Identity == project.Identity;
    }

    private sealed record ProjectObservationCache(int SchemaVersion, Guid ProjectStateId, Guid ConnectionId, Guid CredentialId,
        CachedProjectObservation Observation);
}