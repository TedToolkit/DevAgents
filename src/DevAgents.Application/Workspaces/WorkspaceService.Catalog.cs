// -----------------------------------------------------------------------
// <copyright file="WorkspaceService.Catalog.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Connections;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;

using Microsoft.Extensions.Options;

namespace DevAgents.Application.Workspaces;

public sealed partial class WorkspaceService
{
    private readonly SemaphoreSlim _catalogSyncGate = new(4, 4);

    private readonly CancellationTokenSource _catalogLifetime = new();

    public async Task<WorkspaceCatalogPreview> SynchronizeCatalogAsync(string root, CancellationToken cancellationToken,
        IProgress<ProjectObservation>? progress = null, WorkspaceCatalogPreview? directory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var acquired = false;
        try
        {
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _catalogLifetime.Token);
            cancellationToken = lifetime.Token;
            await _catalogSyncGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            root = await git.ResolveWorkspaceRootAsync(WorkspacePaths.Resolve(Path.GetFullPath(root), "."), cancellationToken)
                .ConfigureAwait(false);
            if (MatchesCatalogRoot(State.Root, root))
            {
                await SynchronizeOpenCatalogAsync(cancellationToken).ConfigureAwait(false);
                return await ReadScheduledCatalogPreviewAsync(root, cancellationToken).ConfigureAwait(false);
            }

            // An independent read/synchronization projection keeps the selected Workspace and its operation claims intact.
            using var catalog = CreateCatalogWorkspace();
            var reported = new Dictionary<RepositoryIdentity, ProjectObservation>();
            if (progress is not null)
            {
                catalog.StateChanged += (_, _) => ReportCatalogProjects(catalog.State, reported, progress);
            }

            try
            {
                await catalog.OpenCatalogAsync(root, cancellationToken, honorCachedInterval: true, directory: directory)
                    .ConfigureAwait(false);
                await catalog.SynchronizeOpenCatalogAsync(cancellationToken, includePresentation: true).ConfigureAwait(false);
                return await catalog.ReadScheduledCatalogPreviewAsync(catalog.State.Root!, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await catalog.CloseAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested || _catalogLifetime.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken.IsCancellationRequested ? cancellationToken : new(true));
        }
        finally
        {
            if (acquired)
            {
                try
                {
                    _catalogSyncGate.Release();
                }
                catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested || _catalogLifetime.IsCancellationRequested)
                {
                    // Disposing the service cancels any outstanding catalog projection.
                }
            }
        }
    }

    private static void ReportCatalogProjects(WorkspaceState state, Dictionary<RepositoryIdentity, ProjectObservation> reported,
        IProgress<ProjectObservation> progress)
    {
        foreach (var project in state.Projects)
        {
            if (project.Issues is { State: IssueSyncState.Pending, Issues.Count: 0, }
                || ReferenceEquals(reported.GetValueOrDefault(project.Registration.Identity), project))
            {
                continue;
            }

            reported[project.Registration.Identity] = project;
            progress.Report(project);
        }
    }

    internal WorkspaceService CreateCatalogWorkspace()
    {
        return new(manifests, credentials, providers, git, history, logger, catalogStore, cache,
            managedObjects, githubDeviceAuth, catalogTasks, Options.Create(_workspaceOptions),
            Options.Create(_providerOptions), Options.Create(_fileLockOptions), taskPreviews)
        { _invalidCredentials = _invalidCredentials, };
    }

    private async Task<WorkspaceCatalogPreview> ReadScheduledCatalogPreviewAsync(string root, CancellationToken cancellationToken)
    {
        var preview = await ReadCatalogPreviewAsync(root, cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!MatchesCatalogRoot(_root, root))
            {
                return preview;
            }

            var now = DateTimeOffset.UtcNow;
            var next = _slots.Values.Select(slot => slot.Observation.Issues.State == IssueSyncState.Disconnected
                ? now.AddSeconds(EffectiveInterval(slot.Observation.Registration)) : slot.Due)
                .DefaultIfEmpty(now.Add(_workspaceOptions.IdleSyncFallbackInterval)).Min();
            if (next <= now)
            {
                next = now.Add(_workspaceOptions.PreviewRefreshInterval);
            }

            return preview with { NextSynchronizationAt = next, };
        }
        finally
        {
            ReleaseGate();
        }
    }

    internal async Task SynchronizeOpenCatalogAsync(CancellationToken cancellationToken, bool includePresentation = false)
    {
        await RefreshDueAsync(cancellationToken).ConfigureAwait(false);
        Task[] flights;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            flights = _slots.Values.Select(slot => slot.InFlight).OfType<Task>()
                .Concat(_attachmentFlight is { } attachment ? [attachment,] : Array.Empty<Task>()).ToArray();
        }
        finally
        {
            ReleaseGate();
        }

        await Task.WhenAll(flights).WaitAsync(cancellationToken).ConfigureAwait(false);
        await RefreshDueAsync(cancellationToken).ConfigureAwait(false);
        if (!includePresentation)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            flights = _slots.Values.SelectMany(slot => new[] { slot.AvatarInFlight, slot.GroupAvatarInFlight, slot.IssueAvatarInFlight, })
                .OfType<Task>().ToArray();
        }
        finally
        {
            ReleaseGate();
        }

        await Task.WhenAll(flights).WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static bool MatchesCatalogRoot(string? first, string second)
    {
        return string.Equals(first, second, OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    public async Task<WorkspaceCatalogPreview> ReadCatalogPreviewAsync(string root, CancellationToken cancellationToken)
    {
        var directory = await ReadCatalogDirectoryAsync(root, cancellationToken).ConfigureAwait(false);
        return await ReadCatalogContentAsync(root, directory, cancellationToken).ConfigureAwait(false);
    }

    public async Task<WorkspaceCatalogPreview> ReadCatalogDirectoryAsync(string root, CancellationToken cancellationToken)
    {
        var state = await ReadCatalogStateAsync(root, cancellationToken).ConfigureAwait(false);
        return new(state.DiscoveredCheckouts, state.Projects.Select(observation =>
            new WorkspaceProjectPreview(observation, [], [], [])).ToArray());
    }

    internal async Task<WorkspaceState> ReadCatalogStateAsync(string root, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var current = State;
        if (MatchesCatalogRoot(current.Root, root) && current.Manifest is not null)
        {
            return current;
        }

        var document = await manifests.PreviewAsync(root, cancellationToken).ConfigureAwait(false);
        if (document is null)
        {
            return new(root, null, [], [], []);
        }

        var projects = document.Manifest.Projects.Select(registration =>
            new ProjectObservation(registration, null, Empty(IssueSyncState.Pending), null) { IsStartupPreview = true, }).ToArray();
        return new(root, document.Manifest, [], projects, document.Checkouts);
    }

    public async Task<WorkspaceCatalogPreview> ReadCatalogContentAsync(string root, WorkspaceCatalogPreview directory,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(directory);
        var current = State;
        var active = MatchesCatalogRoot(current.Root, root) && current.Manifest is not null;
        var observations = active ? current.Projects.ToArray() : directory.Projects.Select(item => item.Project).ToArray();
        var checkouts = active ? current.DiscoveredCheckouts : directory.Checkouts;
        var options = new ParallelOptions()
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = _workspaceOptions.ResolveParallelism(),
        };
        var projectData = new (IReadOnlyList<ManagedIssue> ManagedIssues, IReadOnlyList<PreparedTask> Tasks,
            IReadOnlyList<ManagedReview> Reviews, string? Diagnostic)[observations.Length];
        var generations = new Guid?[observations.Length];
        if (!active)
        {
            var authority = await _connections.ReadAsync(cancellationToken).ConfigureAwait(false);
            var bindings = new CatalogConnection?[observations.Length];
            var distinctCredentials = new HashSet<Guid>();
            for (var index = 0; index < observations.Length; index++)
            {
                var registration = observations[index].Registration;
                var connection = authority.Connections.FirstOrDefault(item => item.Id == registration.ConnectionId
                    && item.AccountId == registration.ConnectionAccountId && item.Provider == registration.Identity.Provider
                    && item.ApiBaseUri == registration.Identity.ApiBaseUri);
                bindings[index] = connection;
                if (connection is not null && InvalidCredentialDiagnostic(connection) is null)
                {
                    distinctCredentials.Add(connection.CredentialId);
                }
            }

            var credentialStates = new System.Collections.Concurrent.ConcurrentDictionary<Guid, bool>();
            var credentialReadsTask = Parallel.ForEachAsync(distinctCredentials, options, async (credentialId, token) =>
                credentialStates[credentialId] = await credentials.ReadAsync(credentialId, token).ConfigureAwait(false) is not null);

            var projectDataTask = Parallel.ForEachAsync(Enumerable.Range(0, observations.Length), options, async (index, token) =>
            {
                var registration = observations[index].Registration;
                projectData[index] = await ReadCatalogProjectDataSafelyAsync(root, registration, token).ConfigureAwait(false);
            });

            var cacheReadsTask = Task.Run(async () =>
            {
                await credentialReadsTask.ConfigureAwait(false);
                await Parallel.ForEachAsync(Enumerable.Range(0, observations.Length), options, async (index, token) =>
                {
                    var registration = observations[index].Registration;
                    var connection = bindings[index];
                    var diagnostic = connection is null ? null : InvalidCredentialDiagnostic(connection);
                    if (connection is null || diagnostic is not null || !credentialStates.GetValueOrDefault(connection.CredentialId))
                    {
                        observations[index] = DisconnectedPreview(registration, diagnostic);
                        return;
                    }

                    generations[index] = connection.CredentialId;
                    var cached = await ReadCacheSafeAsync(root, registration, connection.CredentialId, token, true).ConfigureAwait(false);
                    var reviews = await ResolveCatalogReviewsAsync(root, directory.Projects[index], connection.CredentialId, cached, token)
                        .ConfigureAwait(false);
                    var issues = cached?.Issues ?? Empty(reviews is null ? IssueSyncState.Disconnected : IssueSyncState.Pending);
                    if (issues.State == IssueSyncState.Fresh)
                    {
                        issues = issues with { State = IssueSyncState.Stale, };
                    }

                    if (reviews is { State: IssueSyncState.Fresh, })
                    {
                        reviews = reviews with { State = IssueSyncState.Stale, };
                    }

                    observations[index] = new(registration, cached?.Guidance, issues, cached?.Diagnostic)
                    { Presentation = cached?.Presentation, IsStartupPreview = true, Reviews = reviews, };
                }).ConfigureAwait(false);
            }, cancellationToken);

            await Task.WhenAll(projectDataTask, cacheReadsTask).ConfigureAwait(false);
            var currentAuthority = await _connections.ReadAsync(cancellationToken).ConfigureAwait(false);
            for (var index = 0; index < observations.Length; index++)
            {
                if (bindings[index] is { } binding && (!ConnectionService.Matches(currentAuthority, binding)
                        || InvalidCredentialDiagnostic(binding) is not null))
                {
                    generations[index] = null;
                    observations[index] = DisconnectedPreview(observations[index].Registration);
                }
            }
        }
        else
        {
            var connected = current.Connections.Where(item => item.Connected).ToDictionary(item => item.Connection.Id);
            await Parallel.ForEachAsync(Enumerable.Range(0, observations.Length), options, async (index, token) =>
            {
                var registration = observations[index].Registration;
                generations[index] = connected.GetValueOrDefault(registration.ConnectionId)?.CredentialGeneration;
                projectData[index] = await ReadCatalogProjectDataSafelyAsync(root, registration, token).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }

        var projects = new WorkspaceProjectPreview[observations.Length];
        for (var index = 0; index < observations.Length; index++)
        {
            var data = projectData[index];
            var observation = data.Diagnostic is not null
                ? observations[index] with { Diagnostic = data.Diagnostic, }
                : observations[index];
            projects[index] = new(observation, data.ManagedIssues, data.Tasks, data.Reviews)
            { CredentialGeneration = generations[index], };
        }

        return new(checkouts, projects);
    }

    private static ProjectObservation DisconnectedPreview(ProjectRegistration registration, string? diagnostic = null)
    {
        return new(registration, null, Empty(IssueSyncState.Disconnected, diagnostic), null) { IsStartupPreview = true, };
    }

    private async Task<ReviewObservation?> ResolveCatalogReviewsAsync(string root, WorkspaceProjectPreview previous,
        Guid credentialId, CachedProjectObservation? cached, CancellationToken cancellationToken)
    {
        var reviews = cached?.Reviews;
        if (previous.CredentialGeneration != credentialId || cached?.Issues.State == IssueSyncState.Disconnected
            || previous.Project.Reviews is not { FinishedAt: { } finished, State: IssueSyncState.Fresh or IssueSyncState.Stale, } prior)
        {
            return reviews;
        }

        if (cached is not null)
        {
            return reviews is null or { State: IssueSyncState.Pending, } || reviews.FinishedAt < finished ? prior : reviews;
        }

        // A missing cache can also mean the checkout was unlinked. Verify the binding before reuse.
        var project = previous.Project.Registration;
        try
        {
            return await manifests.MatchesProjectBindingAsync(WorkspacePaths.Resolve(root, project.CheckoutPath), project,
                cancellationToken).ConfigureAwait(false) ? prior : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
            or InvalidDataException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private async Task<(IReadOnlyList<ManagedIssue> ManagedIssues, IReadOnlyList<PreparedTask> Tasks,
        IReadOnlyList<ManagedReview> Reviews, string? Diagnostic)> ReadCatalogProjectDataSafelyAsync(
        string root, ProjectRegistration project, CancellationToken cancellationToken)
    {
        try
        {
            if (project.ProjectStateId == Guid.Empty)
            {
                return ([], [], [], null);
            }

            var checkout = WorkspacePaths.Resolve(root, project.CheckoutPath);
            var tasksTask = ReadCatalogTasksAsync(project, checkout, cancellationToken);
            var managedTask = ReadCatalogManagedAsync(project, checkout, cancellationToken);
            await Task.WhenAll(tasksTask, managedTask).ConfigureAwait(false);
            var visibleTasks = await tasksTask.ConfigureAwait(false);
            var managed = await managedTask.ConfigureAwait(false);
            return managed is null
                ? ([], visibleTasks, [], null)
                : (managed.Issues, visibleTasks, managed.Reviews, null);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException
            or ArgumentException or System.Text.Json.JsonException)
        {
            return ([], [], [], exception.Message);
        }
    }

    private async Task<ManagedProjectData?> ReadCatalogManagedAsync(ProjectRegistration project, string checkout,
        CancellationToken cancellationToken)
    {
        return managedObjects is null
            ? null
            : await managedObjects.ReadAsync(project.ProjectStateId, project.Identity, checkout, cancellationToken)
                .ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<PreparedTask>> ReadCatalogTasksAsync(ProjectRegistration project, string checkout,
        CancellationToken cancellationToken)
    {
        var tasks = catalogTasks is null
            ? null
            : await catalogTasks.ReadAsync(project.ProjectStateId, project.Identity, checkout, cancellationToken).ConfigureAwait(false);
        var previews = taskPreviews is null
            ? null
            : await taskPreviews.ReadForDisplayAsync(project.ProjectStateId, project.Identity, checkout,
                tasks?.TaskHighWater ?? 0, cancellationToken).ConfigureAwait(false);
        return [.. tasks?.Tasks ?? [], .. previews?.Tasks.Select(item => item.Task) ?? [],];
    }
}