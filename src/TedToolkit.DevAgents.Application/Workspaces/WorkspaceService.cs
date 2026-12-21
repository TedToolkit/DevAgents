// -----------------------------------------------------------------------
// <copyright file="WorkspaceService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Logging;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Chat;
using TedToolkit.DevAgents.Application.Connections;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Contracts.Services;
using TedToolkit.DevAgents.Application.Issues;
using TedToolkit.DevAgents.Application.Projects;
using TedToolkit.DevAgents.Application.Tasks;

namespace TedToolkit.DevAgents.Application.Workspaces;

[Singleton]
public sealed partial class WorkspaceService(IWorkspaceManifestStore manifests, IHostCredentialStore credentials,
    IEnumerable<IProjectProvider> providers, IGitCheckoutInspector git, IWorkspaceHistoryStore history,
    ILogger<WorkspaceService> logger, IWorkspaceCacheStore? cache = null, IManagedProjectStore? managedObjects = null)
    : IWorkspaceService, IDisposable
{
    private readonly Dictionary<RepositoryPlatform, IProjectProvider> _providers =
        providers.ToDictionary(item => item.Platform);

    private readonly SemaphoreSlim _gate = new(1);

    private readonly SemaphoreSlim _refreshConcurrency = new(4, 4);

    private readonly Dictionary<RepositoryIdentity, RefreshSlot> _slots = [];

    private readonly HashSet<Guid> _connected = [];

    private readonly HashSet<Guid> _sessionOnly = [];

    private readonly HashSet<Task> _flights = [];

    private CancellationTokenSource? _workspaceCancellation;

    private WorkspaceDocument? _document;

    private string? _root;

    private IReadOnlyList<GitCheckout> _discovered = [];

    private WorkspaceState _state = new(null, null, [], [], []);

    public WorkspaceState State
    {
        get
        {
            return Volatile.Read(ref _state);
        }
    }

    public event EventHandler? StateChanged;

    public async Task OpenAsync(string root, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        root = WorkspacePaths.Resolve(Path.GetFullPath(root), ".");
        if (!Directory.Exists(root))
        {
            LogWorkspaceMissing();
            throw new DirectoryNotFoundException("Choose an existing workspace folder.");
        }

        root = await git.ResolveWorkspaceRootAsync(root, cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var document = await manifests.OpenAsync(root, cancellationToken).ConfigureAwait(false);
            var connectionAccounts = document.Manifest.Connections.ToDictionary(item => item.Id);
            var cached = new Dictionary<RepositoryIdentity, CachedProjectObservation>();
            foreach (var project in document.Manifest.Projects)
            {
                if (connectionAccounts.TryGetValue(project.ConnectionId, out var connection) && IsCompatible(connection, project)
                    && await ReadCacheSafeAsync(root, project, connection.CredentialId ?? connection.Id, cancellationToken)
                        .ConfigureAwait(false) is { } entry)
                {
                    cached.Add(project.Identity, entry);
                }
            }

            Reset();
            _root = root;
            _document = document;
            _workspaceCancellation = new();
            var workspaceToken = _workspaceCancellation.Token;
            foreach (var project in document.Manifest.Projects)
            {
                var slot = new RefreshSlot(project);
                if (cached.TryGetValue(project.Identity, out var entry))
                {
                    var staleIssues = entry.Issues.State == IssueSyncState.Fresh
                        ? entry.Issues with { State = IssueSyncState.Stale, }
                        : entry.Issues;
                    slot.Observation = new(project, entry.Guidance,
                        Reevaluate(staleIssues, project, connectionAccounts[project.ConnectionId].AccountId), entry.Diagnostic);
                }

                _slots.Add(project.Identity, slot);
            }

            var progress = new Progress<GitCheckout>(checkout => TrackFlight(MergeDiscoveredCheckoutAsync(root, checkout, workspaceToken)));
            var discoverTask = git.DiscoverAsync(root, progress, workspaceToken);
            if (discoverTask.IsCompletedSuccessfully)
            {
                _discovered = await discoverTask.ConfigureAwait(false);
                Publish();
                if (document.Manifest.Connections.Count > 0 && HasUnlinkedMatchingCheckouts(document.Manifest))
                {
                    TrackFlight(AttachInBackgroundAsync(workspaceToken));
                }
            }
            else
            {
                _discovered = [];
                Publish();
                TrackFlight(DiscoverAndAttachInBackgroundAsync(root, discoverTask, workspaceToken));
            }

            LogWorkspaceOpened(document.Manifest.Projects.Count, _discovered.Count);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogWorkspaceOpenFailed(exception.GetType().Name);
            throw;
        }
        finally
        {
            ReleaseGate();
        }

        try
        {
            await history.RememberAsync(root, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            // Recent history is optional; workspace registration is already durable.
            LogWorkspaceHistoryFailed(exception.GetType().Name);
        }

        await ScheduleDueAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<RecentWorkspace>> ReadRecentWorkspacesAsync(CancellationToken cancellationToken)
    {
        return history.ReadAsync(cancellationToken);
    }

    public Task ForgetRecentWorkspaceAsync(string path, CancellationToken cancellationToken)
    {
        return history.ForgetAsync(path, cancellationToken);
    }

    public async Task DiscoverAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _discovered = await git.DiscoverAsync(_root!, cancellationToken).ConfigureAwait(false);
            _document = await manifests.OpenAsync(_root!, cancellationToken).ConfigureAwait(false);
            var manifest = RequireManifest();
            foreach (var identity in _slots.Keys.Where(identity => manifest.Projects.All(project => project.Identity != identity))
                .ToArray())
            {
                _slots[identity].Dispose();
                _slots.Remove(identity);
            }

            foreach (var project in manifest.Projects)
            {
                if (!_slots.TryGetValue(project.Identity, out var slot) || slot.Observation.Registration != project)
                {
                    ReplaceSlot(project);
                }
            }

            Publish();
            foreach (var connection in manifest.Connections)
            {
                await AttachDiscoveredProjectsAsync(connection, cancellationToken).ConfigureAwait(false);
            }

            Publish();
        }
        finally
        {
            ReleaseGate();
        }

        await RefreshDueAsync(cancellationToken).ConfigureAwait(false);
    }

    public string ResolveExecutionDirectory(string? relativePath)
    {
        var state = State;
        var root = state.Root ?? throw new InvalidOperationException("Open a workspace first.");
        if (state.Projects.Count == 0
            || (relativePath is not null && state.Projects.All(item => item.Registration.CheckoutPath != relativePath)))
        {
            throw new InvalidOperationException("Connect the project to a supported repository provider before running an agent.");
        }

        var directory = WorkspacePaths.Resolve(root, relativePath ?? ".");
        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException("The selected workspace or checkout is unavailable.");
        }

        return directory;
    }

    public async Task CloseAsync(CancellationToken cancellationToken)
    {
        Task[] pending;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_flights)
            {
                pending = [.. _flights,];
            }

            Reset();
            Publish();
        }
        finally
        {
            ReleaseGate();
        }

        await Task.WhenAll(pending).WaitAsync(cancellationToken).ConfigureAwait(false);
        LogWorkspaceClosed();
    }

    public async Task ConnectAsync(string token, bool allowSessionOnly, Guid? reconnect, CancellationToken cancellationToken,
        WorkspaceRemoteSelection? selection = null, RepositoryPlatform provider = RepositoryPlatform.GitHub,
        string? serverAddress = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var manifest = RequireManifest();
            if (selection is not null && (selection.Root != _root
                || _discovered.All(item => item.RelativePath != selection.RelativePath)))
            {
                throw new InvalidOperationException("The selected workspace or Git checkout changed.");
            }

            var previous = reconnect is { } id ? Connection(id) : null;
            var targetProvider = previous?.Provider ?? provider;
            var apiBaseUri = previous?.ApiBaseUri ?? ProviderEndpoints.NormalizeApiBaseUri(targetProvider, serverAddress);
            var account = await Provider(targetProvider).VerifyAccountAsync(apiBaseUri, token, cancellationToken)
                .ConfigureAwait(false);
            if (account.Id <= 0 || (previous is not null && previous.AccountId != account.Id))
            {
                throw new InvalidOperationException("Reconnect using the original account, or create a new connection.");
            }

            var connectionId = previous?.Id ?? Guid.NewGuid();
            var credentialId = previous?.CredentialId ?? connectionId;
            var selectedProject = selection is null ? null
                : await PrepareSelectedProjectAsync(selection, connectionId, targetProvider, apiBaseUri, token, cancellationToken)
                    .ConfigureAwait(false);
            var oldToken = previous is null ? null
                : await credentials.ReadAsync(credentialId, cancellationToken).ConfigureAwait(false);
            var sessionOnly = await credentials.SaveAsync(credentialId, token, allowSessionOnly, cancellationToken).ConfigureAwait(false);
            var connection = new ProviderConnection(connectionId, targetProvider, apiBaseUri, account.Id, account.Login)
            { CredentialId = credentialId, };
            try
            {
                var updated = manifest with
                {
                    Connections = [.. manifest.Connections.Where(item => item.Id != connectionId), connection,],
                    Projects = selectedProject is null ? manifest.Projects : [.. manifest.Projects, selectedProject,],
                };
                await SaveAsync(updated, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                if (oldToken is null)
                {
                    await credentials.DeleteAsync(credentialId, CancellationToken.None).ConfigureAwait(false);
                }
                else
                {
                    await credentials.SaveAsync(credentialId, oldToken.Token, oldToken.SessionOnly, CancellationToken.None)
                        .ConfigureAwait(false);
                }

                throw;
            }

            SetConnected(connectionId, sessionOnly);
            foreach (var project in manifest.Projects.Where(item => item.ConnectionId == connectionId))
            {
                ReplaceSlot(project);
            }

            if (selectedProject is not null)
            {
                ReplaceSlot(selectedProject);
                if (HasUnlinkedMatchingCheckouts(RequireManifest(), connection) && _workspaceCancellation is { } cancellation)
                {
                    TrackFlight(AttachConnectionInBackgroundAsync(connection, cancellation.Token));
                }
            }
            else
            {
                await AttachDiscoveredProjectsAsync(connection, cancellationToken).ConfigureAwait(false);
            }

            Publish();
            LogConnectionCompleted();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogConnectionFailed(exception.GetType().Name);
            throw;
        }
        finally
        {
            ReleaseGate();
        }

        if (selection is not null)
        {
            await ScheduleDueAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await RefreshDueAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task ConfigureRemoteAsync(string root, string relativePath, RepositoryPlatform provider, string address,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var manifest = RequireManifest();
            if (root != _root || _discovered.All(item => item.RelativePath != relativePath)
                || manifest.Projects.Any(project => project.CheckoutPath == relativePath))
            {
                throw new InvalidOperationException("Select a discovered, unlinked Git checkout.");
            }

            var checkout = WorkspacePaths.Resolve(_root!, relativePath);
            var inspected = await git.ConfigureRemoteAsync(_root!, checkout, provider, address, cancellationToken).ConfigureAwait(false);
            UpdateDiscovered(inspected);
            foreach (var connection in manifest.Connections.Where(item => item.Provider == provider))
            {
                await AttachDiscoveredProjectsAsync(connection, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            ReleaseGate();
        }

        await RefreshDueAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<GitCheckout> InspectCheckoutAsync(string checkout, CancellationToken cancellationToken)
    {
        var root = State.Root ?? throw new InvalidOperationException("Open a workspace first.");
        return git.InspectAsync(root, checkout, cancellationToken);
    }

    public async Task<RepositoryIdentity> RegisterAsync(string checkout, string remoteName, Guid connectionId, bool relink,
        CancellationToken cancellationToken, WorkspaceRemoteSelection? selection = null)
    {
        RepositoryIdentity identity;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var manifest = RequireManifest();
            if (selection is not null && selection.Root != _root)
            {
                throw new InvalidOperationException("The selected workspace changed.");
            }

            var connection = Connection(connectionId);
            var token = await GetVerifiedTokenAsync(connection, cancellationToken).ConfigureAwait(false);
            var inspected = await git.InspectAsync(_root!, checkout, cancellationToken).ConfigureAwait(false);
            var remote = inspected.Remotes.FirstOrDefault(item
                => item.Name == remoteName && ProviderEndpoints.MatchesRemoteHost(item, connection.Provider, connection.ApiBaseUri))
                ?? throw new InvalidOperationException("Select a supported fetch remote.");
            if (selection is not null && (selection.RelativePath != inspected.RelativePath || selection.RemoteName != remote.Name
                || selection.FullName != remote.FullName))
            {
                throw new InvalidOperationException("The selected Git remote changed. Refresh and select it again.");
            }

            var projectPath = ProviderEndpoints.ResolveRemoteProjectPath(remote, connection.Provider, connection.ApiBaseUri);
            var repository = await Provider(connection.Provider)
                .FindRepositoryAsync(connection.ApiBaseUri, projectPath, token, cancellationToken).ConfigureAwait(false);
            identity = new(connection.Provider, connection.ApiBaseUri, repository.Id);
            var existing = manifest.Projects.FirstOrDefault(item => item.Identity == identity);
            if (existing is not null && !relink)
            {
                if (existing.CheckoutPath != inspected.RelativePath || existing.RemoteName != remoteName)
                {
                    throw new InvalidOperationException("Repository already registered. Relink explicitly to replace the checkout.");
                }

                LogProjectRegistered(identity.RepositoryId);
                return identity;
            }

            if (relink && existing is null)
            {
                throw new InvalidOperationException("Relink requires the same verified native repository.");
            }

            var project = existing is null
                ? CreateRegistration(identity, connectionId, repository, inspected.RelativePath, remoteName)
                : existing with { CheckoutPath = inspected.RelativePath, RemoteName = remoteName, };
            await SaveAsync(manifest with { Projects = [.. manifest.Projects.Where(item => item.Identity != identity), project,], },
                cancellationToken).ConfigureAwait(false);
            _connected.Add(connectionId);
            ReplaceSlot(project);
            Publish();
            LogProjectRegistered(identity.RepositoryId);
            if (HasUnlinkedMatchingCheckouts(RequireManifest(), connection) && _workspaceCancellation is { } cancellation)
            {
                TrackFlight(AttachConnectionInBackgroundAsync(connection, cancellation.Token));
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogProjectRegistrationFailed(exception.GetType().Name);
            throw;
        }
        finally
        {
            ReleaseGate();
        }

        if (selection is not null)
        {
            await ScheduleDueAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await RefreshAsync(identity, cancellationToken).ConfigureAwait(false);
        }

        return identity;
    }

    public async Task RemoveAsync(RepositoryIdentity identity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var manifest = RequireManifest();
            await SaveAsync(manifest with { Projects = manifest.Projects.Where(item => item.Identity != identity).ToArray(), },
                cancellationToken).ConfigureAwait(false);
            if (_slots.Remove(identity, out var slot))
            {
                slot.Dispose();
            }

            Publish();
            ScheduleCacheWrite();
        }
        finally
        {
            ReleaseGate();
        }
    }

    public async Task UpdateSettingsAsync(ProjectRegistration registration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(registration);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var manifest = RequireManifest();
            var old = Project(registration.Identity);
            var connection = Connection(registration.ConnectionId);
            if (connection.Provider != old.Identity.Provider || connection.ApiBaseUri != old.Identity.ApiBaseUri)
            {
                throw new InvalidOperationException("Select a connection for the same repository provider and server.");
            }

            var changed = old with
            {
                ConnectionId = registration.ConnectionId,
                TargetBranchOverride = string.IsNullOrWhiteSpace(registration.TargetBranchOverride)
                    ? null : registration.TargetBranchOverride,
                Intake = registration.Intake,
                IssueSyncIntervalSeconds = registration.IssueSyncIntervalSeconds,
            };
            var projectProvider = Provider(old.Identity.Provider);
            if (old.ConnectionId != changed.ConnectionId || !IsCompatible(connection, old))
            {
                if (connection.Provider != changed.Identity.Provider || connection.ApiBaseUri != changed.Identity.ApiBaseUri)
                {
                    throw new InvalidOperationException("Select a Connection compatible with the repository provider and server.");
                }

                var token = await GetVerifiedTokenAsync(connection, cancellationToken).ConfigureAwait(false);
                var repository = await projectProvider
                    .GetRepositoryAsync(old.Identity.ApiBaseUri, old.Identity.RepositoryId, token, cancellationToken)
                    .ConfigureAwait(false);
                if (repository.Id != old.Identity.RepositoryId)
                {
                    throw new InvalidOperationException("The new connection cannot verify the registered repository.");
                }

                changed = changed with { ExpectedAccountId = connection.AccountId, };
            }

            if (old.TargetBranchOverride != changed.TargetBranchOverride && changed.TargetBranchOverride is { } target)
            {
                var token = await GetVerifiedTokenAsync(connection, cancellationToken).ConfigureAwait(false);
                await projectProvider
                    .GetTargetRevisionAsync(old.Identity.ApiBaseUri, old.Identity.RepositoryId, target, token, cancellationToken)
                    .ConfigureAwait(false);
            }

            await SaveAsync(manifest with
            {
                Projects = manifest.Projects.Select(item => item.Identity == old.Identity ? changed : item).ToArray(),
            },
                cancellationToken).ConfigureAwait(false);
            if (old.ConnectionId != changed.ConnectionId || old.ExpectedAccountId != changed.ExpectedAccountId
                || old.TargetBranchOverride != changed.TargetBranchOverride)
            {
                ReplaceSlot(changed);
            }
            else
            {
                var slot = _slots[old.Identity];
                var issues = slot.Observation.Issues;
                slot.Observation = slot.Observation with
                {
                    Registration = changed,
                    Issues = Reevaluate(issues, changed, connection.AccountId),
                };
                slot.Due = (issues.FinishedAt ?? DateTimeOffset.UtcNow).AddSeconds(changed.IssueSyncIntervalSeconds);
            }

            Publish();
        }
        finally
        {
            ReleaseGate();
        }

        await RefreshDueAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RefreshAsync(RepositoryIdentity identity, CancellationToken cancellationToken)
    {
        Task refresh;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_slots.TryGetValue(identity, out var slot))
            {
                return;
            }

            refresh = StartRefreshAsync(slot, DateTimeOffset.UtcNow);
        }
        finally
        {
            ReleaseGate();
        }

        await refresh.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RefreshDueAsync(CancellationToken cancellationToken)
    {
        var refreshes = await ScheduleDueAsync(cancellationToken).ConfigureAwait(false);
        await Task.WhenAll(refreshes).WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<Task[]> ScheduleDueAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = DateTimeOffset.UtcNow;
            return _slots.Values.Where(slot => slot.Due <= now).Select(slot => StartRefreshAsync(slot, now)).ToArray();
        }
        finally
        {
            ReleaseGate();
        }
    }

    public async Task MonitorAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await ScheduleDueAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Window shutdown owns cancellation.
        }
    }

    public void Dispose()
    {
        Reset();
        _refreshConcurrency.Dispose();
        _gate.Dispose();
    }

    private Task StartRefreshAsync(RefreshSlot slot, in DateTimeOffset now)
    {
        if (slot.InFlight is { IsCompleted: false, } active)
        {
            return active;
        }

        if (slot.Observation.Issues.RetryAt is { } retryAt && retryAt > now)
        {
            return Task.CompletedTask;
        }

        var project = slot.Observation.Registration;
        var connection = RequireManifest().Connections.FirstOrDefault(item => item.Id == project.ConnectionId);
        if (connection is null || !IsCompatible(connection, project))
        {
            slot.Observation = slot.Observation with
            {
                Issues = Empty(IssueSyncState.Disconnected, "Select a compatible application Connection in Project Settings."),
            };
            slot.Due = now.AddSeconds(project.IssueSyncIntervalSeconds);
            Publish();
            return Task.CompletedTask;
        }

        slot.InFlight = RefreshCoreAsync(slot, _root!, project, connection, now);
        TrackFlight(slot.InFlight);
        return slot.InFlight;
    }

    private void TrackFlight(Task task)
    {
        lock (_flights)
        {
            _flights.RemoveWhere(item => item.IsCompleted);
            _flights.Add(task);
        }
    }

    private async Task RefreshCoreAsync(RefreshSlot slot, string root, ProjectRegistration project, ProviderConnection connection,
        DateTimeOffset startedAt)
    {
        var cancellationToken = slot.Token;
        NativeRepository? repository = null;
        GuidanceObservation? guidance = null;
        string? localDiagnostic = null;
        IssueObservation observation;
        var prior = slot.Observation.Issues;
        var verified = false;
        var invalidAuthority = false;
        string? token = null;
        string? fingerprint = null;
        var sessionOnly = false;
        var acquired = false;
        var providerName = ProviderDisplayName(connection.Provider);
        try
        {
            await _refreshConcurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            var secret = await credentials.ReadAsync(connection.CredentialId ?? connection.Id, cancellationToken).ConfigureAwait(false);
            token = secret?.Token;
            sessionOnly = secret?.SessionOnly == true;
            if (string.IsNullOrWhiteSpace(token))
            {
                throw new ProviderReadException($"Reconnect the {providerName} account.", true, false);
            }

            fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
            if (!await CheckCredentialGenerationAsync(slot, connection, fingerprint, cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            var projectProvider = Provider(project.Identity.Provider);
            var account = await projectProvider.VerifyAccountAsync(connection.ApiBaseUri, token, cancellationToken)
                .ConfigureAwait(false);
            if (account.Id != connection.AccountId)
            {
                throw new ProviderReadException("The credential belongs to another account. Reconnect.", true, false);
            }

            verified = true;
            repository = await projectProvider
                .GetRepositoryAsync(project.Identity.ApiBaseUri, project.Identity.RepositoryId, token, cancellationToken)
                .ConfigureAwait(false);
            if (repository.Id != project.Identity.RepositoryId)
            {
                throw new ProviderReadException($"{providerName} returned a different repository identity.", true, false);
            }

            var guidanceTask = InspectProjectGuidanceAsync(
                projectProvider, root, project, repository, token, cancellationToken);

            if (!repository.HasIssues)
            {
                (guidance, localDiagnostic) = await guidanceTask.ConfigureAwait(false);
                observation = Empty(IssueSyncState.Unavailable, "Issues are disabled for this repository.");
            }
            else
            {
                var choicesTask = projectProvider.ListChoicesAsync(project.Identity.ApiBaseUri, repository.Id, token, cancellationToken);
                var accumulated = new List<NativeIssue>();
                IReadOnlyList<ObservedIssue> observed = Array.Empty<ObservedIssue>();
                await foreach (var batch in projectProvider
                    .StreamIssuesAsync(project.Identity.ApiBaseUri, repository.Id, token, cancellationToken)
                    .ConfigureAwait(false))
                {
                    if (batch.Count == 0)
                    {
                        continue;
                    }

                    accumulated.AddRange(batch);
                    observed = IssueIntake.Observe(accumulated, project, connection.AccountId);
                    if (prior.FinishedAt is null)
                    {
                        await PublishPartialIssuesAsync(slot, project, observed, startedAt, cancellationToken).ConfigureAwait(false);
                    }
                }

                await Task.WhenAll(choicesTask, guidanceTask).ConfigureAwait(false);
                var choices = await choicesTask.ConfigureAwait(false);
                (guidance, localDiagnostic) = await guidanceTask.ConfigureAwait(false);
                observation = new(IssueSyncState.Fresh, observed, choices, startedAt, DateTimeOffset.UtcNow, null, null);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (ProviderReadException exception)
        {
            LogSynchronizationRejected(project.Identity.RepositoryId, exception.AuthorityInvalid, exception.Transient);
            invalidAuthority = exception.AuthorityInvalid;
            verified = !invalidAuthority && (verified || (fingerprint is not null && slot.CredentialFingerprint == fingerprint));
            var retry = exception.RetryAt ?? (exception.Transient ? DateTimeOffset.UtcNow.AddSeconds(30) : null);
            observation = exception.Transient && verified && fingerprint == slot.CredentialFingerprint && prior.FinishedAt is not null
                ? prior with { State = IssueSyncState.Stale, Diagnostic = exception.Message, RetryAt = retry, }
                : Empty(verified ? IssueSyncState.Unavailable : IssueSyncState.Disconnected, exception.Message, retry);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException
            or HttpRequestException or TimeoutException or OperationCanceledException or InvalidDataException)
        {
            LogSynchronizationFailed(project.Identity.RepositoryId, exception.GetType().Name);
            verified = verified || (fingerprint is not null && slot.CredentialFingerprint == fingerprint);
            const string message = "Synchronization could not complete. Refresh to retry.";
            observation = verified && fingerprint == slot.CredentialFingerprint && prior.FinishedAt is not null
                ? prior with { State = IssueSyncState.Stale, Diagnostic = message, }
                : Empty(IssueSyncState.Unavailable, message);
        }
        finally
        {
            if (acquired)
            {
                try
                {
                    _refreshConcurrency.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Service disposed while background refresh was unwinding.
                }
            }
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        // Claim managed Issue state before acquiring Workspace authority, as in analysis and Task admission.
        IManagedProjectClaim? objectClaim = null;
        if (managedObjects is not null && observation.State == IssueSyncState.Fresh)
        {
            try
            {
                objectClaim = await managedObjects.ClaimAsync(project.ProjectStateId, project.Identity,
                    WorkspacePaths.Resolve(root, project.CheckoutPath), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException or InvalidDataException
                or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                localDiagnostic = "Managed Issue identities could not be persisted. Refresh to retry.";
                LogSynchronizationFailed(project.Identity.RepositoryId, exception.GetType().Name);
            }
        }

        await using var objectLifetime = (objectClaim as IAsyncDisposable ?? Stream.Null).ConfigureAwait(false);

        try
        {
            await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            if (!_slots.TryGetValue(project.Identity, out var current) || !ReferenceEquals(current, slot))
            {
                return;
            }

            if (token is not null
                && token != (await credentials.ReadAsync(connection.CredentialId ?? connection.Id, CancellationToken.None)
                    .ConfigureAwait(false))?.Token)
            {
                _connected.Remove(connection.Id);
                foreach (var linked in _slots.Values.Where(item => item.Observation.Registration.ConnectionId == connection.Id)
                    .Select(item => item.Observation.Registration).ToArray())
                {
                    ReplaceSlot(linked);
                }

                Publish();
                return;
            }

            if (invalidAuthority)
            {
                InvalidateConnection(connection.Id);
                return;
            }

            if (verified)
            {
                SetConnected(connection.Id, sessionOnly);
                slot.CredentialFingerprint = fingerprint;
            }

            var registration = slot.Observation.Registration;
            if (repository is not null)
            {
                var updated = registration with
                {
                    LastKnownOwnerId = repository.OwnerId,
                    LastKnownFullName = repository.FullName,
                    LastKnownDefaultBranch = repository.DefaultBranch,
                };
                if (updated != registration)
                {
                    try
                    {
                        var manifest = RequireManifest();
                        await SaveAsync(manifest with
                        {
                            Projects = manifest.Projects.Select(item => item.Identity == project.Identity ? updated : item).ToArray(),
                        }, CancellationToken.None).ConfigureAwait(false);
                        registration = updated;
                    }
                    catch (Exception exception) when (exception is IOException or InvalidOperationException or InvalidDataException
                        or UnauthorizedAccessException or System.Text.Json.JsonException)
                    {
                        localDiagnostic = "Workspace metadata changed externally. Reopen the workspace.";
                    }
                }
            }

            var currentObservation = Reevaluate(observation, registration, connection.AccountId);
            if (objectClaim is not null && registration.ProjectStateId == project.ProjectStateId
                && registration.CheckoutPath == project.CheckoutPath)
            {
                try
                {
                    await objectClaim.WriteAsync(objectClaim.Data.ObserveIssues(currentObservation.Issues), CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is IOException or InvalidOperationException or InvalidDataException
                    or UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    localDiagnostic = "Managed Issue identities could not be persisted. Refresh to retry.";
                    LogSynchronizationFailed(project.Identity.RepositoryId, exception.GetType().Name);
                }
            }

            slot.Observation = new(registration, guidance, currentObservation, localDiagnostic);
            if (observation.State == IssueSyncState.Fresh)
            {
                LogSynchronizationCompleted(project.Identity.RepositoryId);
            }

            slot.Due = DateTimeOffset.UtcNow.AddSeconds(registration.IssueSyncIntervalSeconds);
            if (observation.RetryAt > slot.Due)
            {
                slot.Due = observation.RetryAt.Value;
            }

            Publish();
            ScheduleCacheWrite();
        }
        finally
        {
            ReleaseGate();
        }
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Opened workspace with {ProjectCount} registered projects and {CheckoutCount} discovered checkouts.")]
    private partial void LogWorkspaceOpened(int projectCount, int checkoutCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The selected workspace folder does not exist.")]
    private partial void LogWorkspaceMissing();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not open the workspace ({ExceptionType}).")]
    private partial void LogWorkspaceOpenFailed(string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not remember the workspace in recent history ({ExceptionType}).")]
    private partial void LogWorkspaceHistoryFailed(string exceptionType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Closed workspace.")]
    private partial void LogWorkspaceClosed();

    [LoggerMessage(Level = LogLevel.Information, Message = "Connected workspace to the repository provider.")]
    private partial void LogConnectionCompleted();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Workspace repository connection failed ({ExceptionType}).")]
    private partial void LogConnectionFailed(string exceptionType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Registered repository {RepositoryId} in the workspace.")]
    private partial void LogProjectRegistered(long repositoryId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Workspace repository registration failed ({ExceptionType}).")]
    private partial void LogProjectRegistrationFailed(string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Target guidance verification failed for repository {RepositoryId} ({ExceptionType}).")]
    private partial void LogGuidanceFailed(long repositoryId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Synchronized issues for repository {RepositoryId}.")]
    private partial void LogSynchronizationCompleted(long repositoryId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Issue synchronization rejected for repository {RepositoryId}. "
            + "Invalid authority: {InvalidAuthority}, transient: {Transient}.")]
    private partial void LogSynchronizationRejected(long repositoryId, bool invalidAuthority, bool transient);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Issue synchronization failed for repository {RepositoryId} ({ExceptionType}).")]
    private partial void LogSynchronizationFailed(long repositoryId, string exceptionType);

    private async Task<(GuidanceObservation? Guidance, string? LocalDiagnostic)> InspectProjectGuidanceAsync(
        IProjectProvider projectProvider, string root, ProjectRegistration project, NativeRepository repository, string token,
        CancellationToken cancellationToken)
    {
        try
        {
            var checkout = WorkspacePaths.Resolve(root, project.CheckoutPath);
            var inspected = await git.InspectAsync(root, checkout, cancellationToken).ConfigureAwait(false);
            var remote = inspected.Remotes.FirstOrDefault(item => item.Name == project.RemoteName
                && ProviderEndpoints.MatchesRemoteHost(item, project.Identity.Provider, project.Identity.ApiBaseUri));
            if (remote is null)
            {
                throw new InvalidOperationException("The selected Git remote no longer identifies this repository.");
            }

            var projectPath = ProviderEndpoints.ResolveRemoteProjectPath(
                remote, project.Identity.Provider, project.Identity.ApiBaseUri);
            var matched = await projectProvider.FindRepositoryAsync(project.Identity.ApiBaseUri, projectPath, token, cancellationToken)
                .ConfigureAwait(false);
            if (matched.Id != repository.Id)
            {
                throw new InvalidOperationException("The selected Git remote no longer identifies this repository.");
            }

            var branch = project.TargetBranchOverride ?? repository.DefaultBranch;
            var revision = await projectProvider
                .GetTargetRevisionAsync(project.Identity.ApiBaseUri, repository.Id, branch, token, cancellationToken)
                .ConfigureAwait(false);
            var guidance = await git.InspectGuidanceAsync(checkout, branch, revision, cancellationToken).ConfigureAwait(false);
            return (guidance, null);
        }
        catch (ProviderReadException exception) when (!exception.AuthorityInvalid && !exception.Transient)
        {
            LogGuidanceFailed(project.Identity.RepositoryId, exception.GetType().Name);
            return (null, exception.Message);
        }
        catch (Exception exception) when (exception is not ProviderReadException
            && exception is (IOException or InvalidOperationException or ArgumentException))
        {
            LogGuidanceFailed(project.Identity.RepositoryId, exception.GetType().Name);
            return (null, "Checkout or target revision needs verification. Check the registered checkout and branch.");
        }
    }

    private async Task PublishPartialIssuesAsync(RefreshSlot slot, ProjectRegistration project, IReadOnlyList<ObservedIssue> observed,
        DateTimeOffset startedAt, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException)
        {
            return;
        }

        try
        {
            if (!_slots.TryGetValue(project.Identity, out var current) || !ReferenceEquals(current, slot)
                || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            var existingChoices = slot.Observation.Issues.Choices;
            slot.Observation = slot.Observation with
            {
                Issues = new(IssueSyncState.Pending, observed, existingChoices, startedAt, null, null, null),
            };
            Publish();
        }
        finally
        {
            ReleaseGate();
        }
    }

    private async Task<bool> CheckCredentialGenerationAsync(RefreshSlot slot, ProviderConnection connection, string fingerprint,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var identity = slot.Observation.Registration.Identity;
            if (!_slots.TryGetValue(identity, out var current) || !ReferenceEquals(current, slot))
            {
                return false;
            }

            var linked = _slots.Values.Where(item => item.Observation.Registration.ConnectionId == connection.Id).ToArray();
            if (linked.All(item => item.CredentialFingerprint is null || item.CredentialFingerprint == fingerprint))
            {
                return true;
            }

            _connected.Remove(connection.Id);
            foreach (var other in linked)
            {
                if (ReferenceEquals(other, slot))
                {
                    other.Observation = new(other.Observation.Registration, null, Empty(IssueSyncState.Pending), null);
                    other.CredentialFingerprint = null;
                }
                else
                {
                    ReplaceSlot(other.Observation.Registration);
                }
            }

            Publish();
            return true;
        }
        finally
        {
            ReleaseGate();
        }
    }

    private async Task<ProjectRegistration> PrepareSelectedProjectAsync(WorkspaceRemoteSelection selection, Guid connectionId,
        RepositoryPlatform provider, Uri apiBaseUri, string token, CancellationToken cancellationToken)
    {
        var path = WorkspacePaths.Resolve(_root!, selection.RelativePath);
        var checkout = await git.InspectAsync(_root!, path, cancellationToken).ConfigureAwait(false);
        var remote = checkout.Remotes.FirstOrDefault(item
            => item.Name == selection.RemoteName && item.FullName == selection.FullName
            && ProviderEndpoints.MatchesRemoteHost(item, provider, apiBaseUri))
            ?? throw new InvalidOperationException("The selected Git remote changed. Refresh and select it again.");
        var projectPath = ProviderEndpoints.ResolveRemoteProjectPath(remote, provider, apiBaseUri);
        var repository = await Provider(provider).FindRepositoryAsync(apiBaseUri, projectPath, token, cancellationToken)
            .ConfigureAwait(false);
        var identity = new RepositoryIdentity(provider, apiBaseUri, repository.Id);
        if (RequireManifest().Projects.Any(project => project.Identity == identity || project.CheckoutPath == checkout.RelativePath))
        {
            throw new InvalidOperationException("Repository or checkout already registered. Relink explicitly if needed.");
        }

        UpdateDiscovered(checkout);
        return CreateRegistration(identity, connectionId, repository, checkout.RelativePath, remote.Name);
    }

    private static ProjectRegistration CreateRegistration(RepositoryIdentity identity, in Guid connectionId, NativeRepository repository,
        string checkoutPath, string remoteName)
    {
        var registration = new ProjectRegistration(identity, connectionId, repository.OwnerId, repository.FullName,
            repository.DefaultBranch, checkoutPath, remoteName, null, IssueIntakeRule.Default, 60);
        return registration with { ProjectStateId = Guid.NewGuid(), };
    }

    private async Task AttachDiscoveredProjectsAsync(ProviderConnection connection, CancellationToken cancellationToken)
    {
        if (!HasUnlinkedMatchingCheckouts(RequireManifest(), connection))
        {
            return;
        }

        var matchingCheckouts = _discovered
            .Where(item => item.Remotes.Any(remote
                => ProviderEndpoints.MatchesRemoteHost(remote, connection.Provider, connection.ApiBaseUri)))
            .ToArray();
        string token;
        try
        {
            token = await GetVerifiedTokenAsync(connection, cancellationToken).ConfigureAwait(false);
        }
        catch (ProviderReadException exception)
        {
            foreach (var checkout in matchingCheckouts)
            {
                UpdateDiscovered(checkout with { Diagnostic = exception.Message, });
            }

            return;
        }

        var projectProvider = Provider(connection.Provider);
        foreach (var checkout in matchingCheckouts)
        {
            var manifest = RequireManifest();
            if (manifest.Projects.Any(project => project.CheckoutPath == checkout.RelativePath))
            {
                continue;
            }

            try
            {
                var path = WorkspacePaths.Resolve(_root!, checkout.RelativePath);
                var inspected = await git.InspectAsync(_root!, path, cancellationToken).ConfigureAwait(false);
                UpdateDiscovered(inspected);
                var matchingRemotes = inspected.Remotes
                    .Where(item => ProviderEndpoints.MatchesRemoteHost(item, connection.Provider, connection.ApiBaseUri))
                    .ToArray();
                var remote = matchingRemotes.FirstOrDefault(item => item.Name == "origin")
                    ?? (matchingRemotes.Length == 1 ? matchingRemotes[0] : null);
                if (remote is null)
                {
                    continue;
                }

                var projectPath = ProviderEndpoints.ResolveRemoteProjectPath(remote, connection.Provider, connection.ApiBaseUri);
                var repository = await projectProvider.FindRepositoryAsync(connection.ApiBaseUri, projectPath, token, cancellationToken)
                    .ConfigureAwait(false);
                var identity = new RepositoryIdentity(connection.Provider, connection.ApiBaseUri, repository.Id);
                if (manifest.Projects.Any(project => project.Identity == identity))
                {
                    UpdateDiscovered(inspected with { Diagnostic = "Repository already registered. Relink if needed.", });
                    continue;
                }

                var project = CreateRegistration(identity, connection.Id, repository, inspected.RelativePath, remote.Name);
                await SaveAsync(manifest with { Projects = [.. manifest.Projects, project,], }, cancellationToken)
                    .ConfigureAwait(false);
                ReplaceSlot(project);
                Publish();
            }
            catch (ProviderReadException exception)
            {
                UpdateDiscovered(checkout with { Diagnostic = exception.Message, });
                if (exception.AuthorityInvalid)
                {
                    InvalidateConnection(connection.Id);
                    return;
                }

                if (exception.Transient)
                {
                    return;
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException
                or UnauthorizedAccessException)
            {
                UpdateDiscovered(checkout with { Diagnostic = "The checkout changed or is unavailable. Refresh Git projects.", });
            }
            catch (InvalidOperationException exception)
            {
                UpdateDiscovered(checkout with { Diagnostic = exception.Message, });
            }
        }
    }

    private void UpdateDiscovered(GitCheckout updated)
    {
        _discovered = _discovered.Select(item => item.RelativePath == updated.RelativePath ? updated : item).ToArray();
        Publish();
    }

    private async Task<string> GetVerifiedTokenAsync(ProviderConnection connection, CancellationToken cancellationToken)
    {
        var providerName = ProviderDisplayName(connection.Provider);
        try
        {
            var secret = await credentials.ReadAsync(connection.CredentialId ?? connection.Id, cancellationToken).ConfigureAwait(false);
            var token = secret?.Token;
            if (string.IsNullOrWhiteSpace(token))
            {
                throw new ProviderReadException($"No credential is available. Reconnect the {providerName} account.", true, false);
            }

            var account = await Provider(connection.Provider)
                .VerifyAccountAsync(connection.ApiBaseUri, token, cancellationToken).ConfigureAwait(false);
            if (account.Id != connection.AccountId)
            {
                throw new ProviderReadException($"The credential belongs to a different {providerName} account. Reconnect.", true, false);
            }

            SetConnected(connection.Id, secret!.SessionOnly);
            return token;
        }
        catch (ProviderReadException exception) when (exception.AuthorityInvalid)
        {
            InvalidateConnection(connection.Id);
            throw;
        }
    }

    private void InvalidateConnection(Guid connectionId)
    {
        _connected.Remove(connectionId);
        var providerName = RequireManifest().Connections.FirstOrDefault(item => item.Id == connectionId) is { } connection
            ? ProviderDisplayName(connection.Provider)
            : "repository";
        var linked = _slots.Values.Where(item => item.Observation.Registration.ConnectionId == connectionId)
            .Select(item => item.Observation.Registration).ToArray();
        foreach (var project in linked)
        {
            ReplaceSlot(project);
            var disconnected = _slots[project.Identity];
            disconnected.Observation = disconnected.Observation with
            {
                Issues = Empty(IssueSyncState.Disconnected, $"Reconnect the {providerName} account."),
            };
            disconnected.Due = DateTimeOffset.UtcNow.AddSeconds(project.IssueSyncIntervalSeconds);
        }

        Publish();
    }

    private static IssueObservation Reevaluate(IssueObservation issues, ProjectRegistration registration, long accountId)
    {
        return issues with
        {
            Issues = issues.Issues.Select(item => item with
            {
                IsCandidate = issues.State == IssueSyncState.Fresh && IssueIntake.Matches(item.Issue, registration.Intake, accountId),
            }).ToArray(),
        };
    }

    private static IssueObservation Empty(IssueSyncState state, string? diagnostic = null, DateTimeOffset? retryAt = null)
    {
        return new(state, [], new([], [], []), null, null, retryAt, diagnostic);
    }

    private void ReplaceSlot(ProjectRegistration project)
    {
        project = _document?.Manifest.Projects.FirstOrDefault(item => item.Identity == project.Identity) ?? project;
        if (_slots.Remove(project.Identity, out var previous))
        {
            previous.Dispose();
        }

        _slots.Add(project.Identity, new(project));
    }

    private void Reset()
    {
        _workspaceCancellation?.Cancel();
        _workspaceCancellation?.Dispose();
        _workspaceCancellation = null;
        foreach (var slot in _slots.Values)
        {
            slot.Dispose();
        }

        _slots.Clear();
        _discovered = [];
        _connected.Clear();
        _sessionOnly.Clear();
        _root = null;
        _document = null;
    }

    private bool HasUnlinkedMatchingCheckouts(WorkspaceManifest manifest, ProviderConnection? specificConnection = null)
    {
        var linked = manifest.Projects.Select(project => project.CheckoutPath).ToHashSet(StringComparer.Ordinal);
        IEnumerable<ProviderConnection> connections = specificConnection is null ? manifest.Connections : [specificConnection,];
        return _discovered.Any(item => !linked.Contains(item.RelativePath)
            && connections.Any(connection => item.Remotes.Any(remote
                => ProviderEndpoints.MatchesRemoteHost(remote, connection.Provider, connection.ApiBaseUri))));
    }

    private static string ProviderDisplayName(RepositoryPlatform provider)
    {
        return provider switch
        {
            RepositoryPlatform.GitHub => "GitHub",
            RepositoryPlatform.GitLab => "GitLab",
            _ => provider.ToString(),
        };
    }

    private async Task MergeDiscoveredCheckoutAsync(string root, GitCheckout checkout, CancellationToken cancellationToken)
    {
        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            if (_root != root || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (_discovered.Any(item => item.RelativePath == checkout.RelativePath))
            {
                UpdateDiscovered(checkout);
            }
            else
            {
                _discovered = [.. _discovered, checkout,];
                Publish();
            }
        }
        finally
        {
            ReleaseGate();
        }
    }

    private async Task DiscoverAndAttachInBackgroundAsync(string root, Task<IReadOnlyList<GitCheckout>> discoverTask,
        CancellationToken cancellationToken)
    {
        try
        {
            var discovered = await discoverTask.ConfigureAwait(false);
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_root != root)
                {
                    return;
                }

                _discovered = discovered;
                Publish();
                var manifest = _document?.Manifest;
                if (manifest is null || manifest.Connections.Count == 0 || !HasUnlinkedMatchingCheckouts(manifest))
                {
                    return;
                }
            }
            finally
            {
                ReleaseGate();
            }

            await AttachInBackgroundAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Workspace closed or reopened before background discovery finished.
        }
    }

    private async Task AttachConnectionInBackgroundAsync(ProviderConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            string root;
            GitCheckout[] matchingCheckouts;
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_root is null || _document is null)
                {
                    return;
                }

                root = _root;
                var linked = _document.Manifest.Projects.Select(project => project.CheckoutPath).ToHashSet(StringComparer.Ordinal);
                matchingCheckouts = _discovered
                    .Where(item => !linked.Contains(item.RelativePath)
                        && item.Remotes.Any(remote
                            => ProviderEndpoints.MatchesRemoteHost(remote, connection.Provider, connection.ApiBaseUri)))
                    .ToArray();
            }
            finally
            {
                ReleaseGate();
            }

            if (matchingCheckouts.Length == 0)
            {
                return;
            }

            string token;
            try
            {
                token = await GetVerifiedTokenForBackgroundAsync(connection, cancellationToken).ConfigureAwait(false);
            }
            catch (ProviderReadException exception)
            {
                await MarkCheckoutsDiagnosticAsync(root, matchingCheckouts, exception.Message, exception.AuthorityInvalid,
                    connection.Id, cancellationToken).ConfigureAwait(false);
                return;
            }

            var projectProvider = Provider(connection.Provider);
            foreach (var checkout in matchingCheckouts)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var path = WorkspacePaths.Resolve(root, checkout.RelativePath);
                    var inspected = await git.InspectAsync(root, path, cancellationToken).ConfigureAwait(false);
                    var matchingRemotes = inspected.Remotes
                        .Where(item => ProviderEndpoints.MatchesRemoteHost(item, connection.Provider, connection.ApiBaseUri))
                        .ToArray();
                    var remote = matchingRemotes.FirstOrDefault(item => item.Name == "origin")
                        ?? (matchingRemotes.Length == 1 ? matchingRemotes[0] : null);
                    if (remote is null)
                    {
                        continue;
                    }

                    var projectPath = ProviderEndpoints.ResolveRemoteProjectPath(remote, connection.Provider, connection.ApiBaseUri);
                    var repository = await projectProvider
                        .FindRepositoryAsync(connection.ApiBaseUri, projectPath, token, cancellationToken)
                        .ConfigureAwait(false);
                    var identity = new RepositoryIdentity(connection.Provider, connection.ApiBaseUri, repository.Id);

                    await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        if (_root != root || _document is null)
                        {
                            return;
                        }

                        UpdateDiscovered(inspected);
                        var manifest = RequireManifest();
                        if (manifest.Projects.Any(project => project.CheckoutPath == inspected.RelativePath))
                        {
                            continue;
                        }

                        if (manifest.Projects.Any(project => project.Identity == identity))
                        {
                            UpdateDiscovered(inspected with { Diagnostic = "Repository already registered. Relink if needed.", });
                            continue;
                        }

                        var project = CreateRegistration(identity, connection.Id, repository, inspected.RelativePath, remote.Name);
                        await SaveAsync(manifest with { Projects = [.. manifest.Projects, project,], }, cancellationToken)
                            .ConfigureAwait(false);
                        ReplaceSlot(project);
                        Publish();
                        _ = StartRefreshAsync(_slots[identity], DateTimeOffset.UtcNow);
                    }
                    finally
                    {
                        ReleaseGate();
                    }
                }
                catch (ProviderReadException exception)
                {
                    await MarkCheckoutsDiagnosticAsync(root, [checkout,], exception.Message, exception.AuthorityInvalid,
                        connection.Id, cancellationToken).ConfigureAwait(false);
                    if (exception.AuthorityInvalid || exception.Transient)
                    {
                        return;
                    }
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException
                    or UnauthorizedAccessException)
                {
                    await MarkCheckoutsDiagnosticAsync(root, [checkout,],
                        "The checkout changed or is unavailable. Refresh Git projects.", false, connection.Id, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (InvalidOperationException exception)
                {
                    await MarkCheckoutsDiagnosticAsync(root, [checkout,], exception.Message, false, connection.Id, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Workspace closed or reopened before background attachment finished.
        }
    }

    private async Task<string> GetVerifiedTokenForBackgroundAsync(ProviderConnection connection, CancellationToken cancellationToken)
    {
        var providerName = ProviderDisplayName(connection.Provider);
        var secret = await credentials.ReadAsync(connection.CredentialId ?? connection.Id, cancellationToken).ConfigureAwait(false);
        var token = secret?.Token;
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ProviderReadException($"No credential is available. Reconnect the {providerName} account.", true, false);
        }

        var account = await Provider(connection.Provider)
            .VerifyAccountAsync(connection.ApiBaseUri, token, cancellationToken).ConfigureAwait(false);
        if (account.Id != connection.AccountId)
        {
            throw new ProviderReadException($"The credential belongs to a different {providerName} account. Reconnect.", true, false);
        }

        return token;
    }

    private async Task MarkCheckoutsDiagnosticAsync(string root, IReadOnlyList<GitCheckout> checkouts, string diagnostic,
        bool invalidAuthority, Guid connectionId, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_root != root)
            {
                return;
            }

            foreach (var checkout in checkouts)
            {
                UpdateDiscovered(checkout with { Diagnostic = diagnostic, });
            }

            if (invalidAuthority)
            {
                InvalidateConnection(connectionId);
            }
        }
        finally
        {
            ReleaseGate();
        }
    }

    private async Task AttachInBackgroundAsync(CancellationToken cancellationToken)
    {
        try
        {
            ProviderConnection[] connections;
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var manifest = _document?.Manifest;
                if (manifest is null || !HasUnlinkedMatchingCheckouts(manifest))
                {
                    return;
                }

                connections = [.. manifest.Connections,];
            }
            finally
            {
                ReleaseGate();
            }

            foreach (var connection in connections)
            {
                await AttachConnectionInBackgroundAsync(connection, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Workspace closed or reopened before background attachment finished.
        }
    }

    private async Task<CachedProjectObservation?> ReadCacheSafeAsync(string root, ProjectRegistration project, Guid credentialId,
        CancellationToken cancellationToken)
    {
        if (cache is null)
        {
            return null;
        }

        try
        {
            return await cache.ReadAsync(WorkspacePaths.Resolve(root, project.CheckoutPath), project, credentialId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
            or InvalidDataException or InvalidOperationException)
        {
            return null;
        }
    }

    private void ScheduleCacheWrite()
    {
        if (cache is null || _root is null || _document is null || _workspaceCancellation is not { IsCancellationRequested: false, })
        {
            return;
        }

        foreach (var slot in _slots.Values.ToArray())
        {
            var project = slot.Observation.Registration;
            var connection = _document.Manifest.Connections.FirstOrDefault(item => item.Id == project.ConnectionId);
            if (connection is null || !IsCompatible(connection, project))
            {
                continue;
            }

            var snapshot = new CachedProjectObservation(project.Identity, slot.Observation.Guidance, slot.Observation.Issues,
                slot.Observation.Diagnostic);
            TrackFlight(WriteCacheSafeAsync(WorkspacePaths.Resolve(_root, project.CheckoutPath), project,
                connection.CredentialId ?? connection.Id, snapshot,
                CancellationToken.None));
        }
    }

    private async Task WriteCacheSafeAsync(string checkout, ProjectRegistration project, Guid credentialId,
        CachedProjectObservation snapshot, CancellationToken cancellationToken)
    {
        if (cache is null)
        {
            return;
        }

        try
        {
            await cache.WriteAsync(checkout, project, credentialId, snapshot, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OperationCanceledException
            or InvalidDataException or InvalidOperationException)
        {
            // Observation cache is a best-effort performance optimization.
        }
    }

    private WorkspaceManifest RequireManifest()
    {
        return _document?.Manifest ?? throw new InvalidOperationException("Open a workspace first.");
    }

    private IProjectProvider Provider(RepositoryPlatform platform)
    {
        return _providers.TryGetValue(platform, out var provider)
            ? provider
            : throw new InvalidOperationException($"The {platform} repository provider is unavailable.");
    }

    private ProviderConnection Connection(Guid id)
    {
        return RequireManifest().Connections.FirstOrDefault(item => item.Id == id)
            ?? throw new InvalidOperationException("Select a registered repository connection.");
    }

    private static bool IsCompatible(ProviderConnection connection, ProjectRegistration project)
    {
        return connection.Provider == project.Identity.Provider && connection.ApiBaseUri == project.Identity.ApiBaseUri
            && project.ExpectedAccountId == connection.AccountId;
    }

    private ProviderConnection Connection(ProjectRegistration project)
    {
        var connection = Connection(project.ConnectionId);
        if (IsCompatible(connection, project))
        {
            return connection;
        }

        throw new InvalidOperationException("Select a compatible application Connection in Project Settings.");
    }

    private ProjectRegistration Project(RepositoryIdentity identity)
    {
        return RequireManifest().Projects.FirstOrDefault(item => item.Identity == identity)
            ?? throw new InvalidOperationException("The project is no longer registered.");
    }

    private async Task SaveAsync(WorkspaceManifest manifest, CancellationToken cancellationToken)
    {
        _document = await manifests.WriteAsync(_root!, manifest, _document!.Revision, cancellationToken).ConfigureAwait(false);
    }

    private void ReleaseGate()
    {
        try
        {
            _gate.Release();
        }
        catch (ObjectDisposedException)
        {
            // Service disposed while a background operation was releasing the gate.
        }
    }

    private void SetConnected(in Guid id, in bool sessionOnly)
    {
        _connected.Add(id);
        if (sessionOnly)
        {
            _sessionOnly.Add(id);
        }
        else
        {
            _sessionOnly.Remove(id);
        }
    }

    private void Publish()
    {
        var connections = _document?.Manifest.Connections.Select(item => new ConnectionObservation(item,
                _connected.Contains(item.Id), _sessionOnly.Contains(item.Id)))
            .ToArray() ?? Array.Empty<ConnectionObservation>();
        Volatile.Write(ref _state, new(_root, _document?.Manifest, connections,
            _slots.Values.Select(item => item.Observation).ToArray(), _discovered));
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    [Singleton<IWorkspaceService>]
    internal static IWorkspaceService AsContract(WorkspaceService service)
    {
        return service;
    }

    internal async Task<TaskWorkspaceContext> CaptureTaskContextAsync(RepositoryIdentity identity,
        IReadOnlyList<TaskIssueSelection> selection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if (selection.Count == 0 || selection.Select(item => item.IssueId).Distinct().Count() != selection.Count)
        {
            throw new InvalidOperationException("Select one or more distinct eligible Issues.");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var manifest = RequireManifest();
            var registration = Project(identity);
            var slot = _slots[identity];
            SelectedSources(slot.Observation.Issues, selection);
            var root = _root!;
            var document = _document!;
            var manifestClaim = await manifests.ClaimAsync(root, cancellationToken).ConfigureAwait(false);
            await using var manifestLifetime = manifestClaim.ConfigureAwait(false);
            await VerifyManifestAsync(root, document.Revision, cancellationToken).ConfigureAwait(false);
            var connection = Connection(registration);
            var credentialClaim = await credentials.ClaimAsync(connection.CredentialId ?? connection.Id, cancellationToken)
                .ConfigureAwait(false);
            await using var credentialLifetime = credentialClaim.ConfigureAwait(false);
            var token = await GetVerifiedTokenAsync(connection, cancellationToken).ConfigureAwait(false);
            var repository = await VerifyRepositoryAsync(root, registration, token, cancellationToken).ConfigureAwait(false);
            var issues = await Provider(identity.Provider)
                .ListIssuesAsync(identity.ApiBaseUri, identity.RepositoryId, token, cancellationToken).ConfigureAwait(false);
            var fresh = IssueIntake.Observe(issues, registration, connection.AccountId);
            var sources = SelectSources(fresh, selection);
            var directory = WorkspacePaths.Resolve(root, registration.CheckoutPath);
            var target = await ReadBranchAsync(directory, identity, registration.TargetBranchOverride ?? repository.DefaultBranch,
                token, cancellationToken).ConfigureAwait(false);
            return new(manifest.WorkspaceId, root, registration, document.Revision, slot, Fingerprint(token), directory, sources, target);
        }
        finally
        {
            ReleaseGate();
        }
    }

    internal async Task<T> WithChatProjectAsync<T>(ChatContext context, string? targetBranch,
        Func<ChatProjectContext, string, CancellationToken, Task<T>> action, CancellationToken cancellationToken,
        bool includeGuidance = true, long? discussionIssueId = null)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var manifest = RequireManifest();
            var registration = Project(context.Project);
            if (manifest.WorkspaceId != context.WorkspaceId && registration.ProjectStateId != context.WorkspaceId)
            {
                throw new InvalidOperationException("The selected Workspace changed.");
            }

            var root = _root!;
            var manifestClaim = await manifests.ClaimAsync(root, cancellationToken).ConfigureAwait(false);
            await using var manifestLifetime = manifestClaim.ConfigureAwait(false);
            await VerifyManifestAsync(root, _document!.Revision, cancellationToken).ConfigureAwait(false);
            var connection = Connection(registration);
            var credentialClaim = await credentials.ClaimAsync(connection.CredentialId ?? connection.Id, cancellationToken)
                .ConfigureAwait(false);
            await using var credentialLifetime = credentialClaim.ConfigureAwait(false);
            var token = await GetVerifiedTokenAsync(connection, cancellationToken).ConfigureAwait(false);
            var repository = await VerifyRepositoryAsync(root, registration, token, cancellationToken).ConfigureAwait(false);
            var directory = WorkspacePaths.Resolve(root, registration.CheckoutPath);
            var branch = targetBranch ?? registration.TargetBranchOverride ?? repository.DefaultBranch;
            IReadOnlyDictionary<string, string> guidance = new Dictionary<string, string>();
            string? targetRevision = null;
            if (includeGuidance)
            {
                var target = await ReadBranchAsync(directory, context.Project, branch, token, cancellationToken).ConfigureAwait(false);
                if (target.Diagnostic is { } diagnostic)
                {
                    throw new InvalidOperationException(diagnostic);
                }

                guidance = target.Guidance;
                targetRevision = target.Revision;
            }

            var issues = await Provider(context.Project.Provider)
                .ListIssuesAsync(context.Project.ApiBaseUri, context.Project.RepositoryId, token, cancellationToken).ConfigureAwait(false);
            NativeIssueDiscussion? discussion = null;
            if (discussionIssueId is { } issueId)
            {
                var issue = issues.SingleOrDefault(item => item.Id == issueId)
                    ?? throw new InvalidOperationException("The selected native Issue is unavailable.");
                discussion = await ReadDiscussionAsync(context.Project, issue, token, cancellationToken).ConfigureAwait(false);
            }

            var authority = ChatProjectData.Digest(FormattableString.Invariant(
                $"{connection.Id:N}|{connection.AccountId}|{Fingerprint(token)}|{registration.CheckoutPath}|{registration.RemoteName}"));
            var captured = new ChatProjectContext(directory, repository.FullName, branch, guidance, issues, authority,
                targetRevision, discussion);
            return await action(captured, token, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    internal async Task CheckChatTextAsync(ChatContext context, string text, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await CheckChatTextWhileAuthorityHeldAsync(context, text, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Checks content while the Workspace authority gate is already held by the caller.</summary>
    internal async Task CheckChatTextWhileAuthorityHeldAsync(ChatContext context, string text, CancellationToken cancellationToken)
    {
        var manifest = RequireManifest();
        if (manifest.Projects.FirstOrDefault(item => item.Identity == context.Project) is not { } registration
            || (manifest.WorkspaceId != context.WorkspaceId && registration.ProjectStateId != context.WorkspaceId))
        {
            throw new InvalidOperationException("The selected Workspace or Project changed.");
        }

        foreach (var connection in manifest.Connections)
        {
            var credential = await credentials.ReadAsync(connection.CredentialId ?? connection.Id, cancellationToken)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(credential?.Token) && text.Contains(credential.Token, StringComparison.Ordinal))
            {
                throw new InvalidDataException("Chat content contains a host credential.");
            }
        }
    }

    internal Task<TaskBranchContext> ReadTaskBranchAsync(TaskWorkspaceContext context, string branch,
        in CancellationToken cancellationToken)
    {
        return WithTaskAuthorityAsync(context, (token, _, cancellation) =>
            ReadBranchAsync(context.WorkingDirectory, context.Registration.Identity, branch, token, cancellation), cancellationToken);
    }

    internal async Task CommitTaskContextAsync(TaskWorkspaceContext context, IReadOnlyDictionary<string, string> targets,
        Func<CancellationToken, Task> commit, CancellationToken cancellationToken,
        IReadOnlyList<NativeIssueDiscussion>? discussions = null)
    {
        await WithTaskAuthorityAsync(context, async (token, sources, cancellation) =>
        {
            var projectProvider = Provider(context.Registration.Identity.Provider);
            foreach (var target in targets)
            {
                var revision = await projectProvider.GetTargetRevisionAsync(context.Registration.Identity.ApiBaseUri,
                    context.Registration.Identity.RepositoryId, target.Key, token, cancellation).ConfigureAwait(false);
                if (revision != target.Value)
                {
                    throw new InvalidOperationException("A Task target changed during preparation. Refresh and retry.");
                }
            }

            foreach (var discussion in discussions ?? [])
            {
                var source = sources.SingleOrDefault(item => item.Reference == discussion.Source)
                    ?? throw new InvalidOperationException("An Issue discussion source was superseded.");
                var verified = await ReadDiscussionAsync(context.Registration.Identity, source.Issue, token, cancellation)
                    .ConfigureAwait(false);
                if (!verified.IsAvailable || !discussion.IsAvailable || verified.Digest != discussion.Digest)
                {
                    throw new InvalidOperationException("Native Issue discussion changed during Task preparation. Analyze again.");
                }
            }

            await commit(cancellation).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    internal Task<IReadOnlyDictionary<long, NativeIssueDiscussion>> ReadTaskDiscussionsAsync(TaskWorkspaceContext context,
        in CancellationToken cancellationToken)
    {
        return WithTaskAuthorityAsync<IReadOnlyDictionary<long, NativeIssueDiscussion>>(context, async (token, sources, cancellation) =>
        {
            var discussions = new Dictionary<long, NativeIssueDiscussion>();
            foreach (var source in sources)
            {
                discussions.Add(source.Issue.Id, await ReadDiscussionAsync(context.Registration.Identity, source.Issue,
                    token, cancellation).ConfigureAwait(false));
            }

            return discussions;
        }, cancellationToken);
    }

    private async Task<NativeIssueDiscussion> ReadDiscussionAsync(RepositoryIdentity project, NativeIssue issue,
        string token, CancellationToken cancellationToken)
    {
        var source = new TaskIssueSelection(issue.Id, IssueIntake.Revision(issue, project.RepositoryId));
        try
        {
            var comments = await Provider(project.Provider).ListIssueCommentsAsync(project.ApiBaseUri, project.RepositoryId,
                issue.Number, token, cancellationToken).ConfigureAwait(false);
            return IssueDiscussionEvidence.Create(source, issue.Author, comments);
        }
        catch (ProviderReadException exception) when (!exception.AuthorityInvalid)
        {
            return IssueDiscussionEvidence.Unavailable(source, issue.Author, exception.Message);
        }
        catch (NotSupportedException exception)
        {
            return IssueDiscussionEvidence.Unavailable(source, issue.Author, exception.Message);
        }
    }

    private async Task<T> WithTaskAuthorityAsync<T>(TaskWorkspaceContext context,
        Func<string, IReadOnlyList<ObservedIssue>, CancellationToken, Task<T>> action,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_root != context.Root || _document?.Revision != context.ManifestRevision
                || _document.Manifest.WorkspaceId != context.WorkspaceId
                || !_slots.TryGetValue(context.Registration.Identity, out var current) || !ReferenceEquals(current, context.Slot))
            {
                throw new InvalidOperationException("The selected Workspace or Project changed.");
            }

            var manifestClaim = await manifests.ClaimAsync(context.Root, cancellationToken).ConfigureAwait(false);
            await using var manifestLifetime = manifestClaim.ConfigureAwait(false);
            await VerifyManifestAsync(context.Root, context.ManifestRevision, cancellationToken).ConfigureAwait(false);
            var registration = Project(context.Registration.Identity);
            var connection = Connection(registration);
            var credentialClaim = await credentials.ClaimAsync(connection.CredentialId ?? connection.Id, cancellationToken)
                .ConfigureAwait(false);
            await using var credentialLifetime = credentialClaim.ConfigureAwait(false);
            var token = await GetVerifiedTokenAsync(connection, cancellationToken).ConfigureAwait(false);
            if (Fingerprint(token) != context.CredentialFingerprint)
            {
                throw new InvalidOperationException("The credential changed during Task preparation.");
            }

            var repository = await VerifyRepositoryAsync(context.Root, registration, token, cancellationToken).ConfigureAwait(false);
            if ((registration.TargetBranchOverride ?? repository.DefaultBranch) != context.Target.Branch)
            {
                throw new InvalidOperationException("The default target changed during preparation.");
            }

            var issues = await Provider(registration.Identity.Provider)
                .ListIssuesAsync(registration.Identity.ApiBaseUri, registration.Identity.RepositoryId, token, cancellationToken)
                .ConfigureAwait(false);
            var fresh = IssueIntake.Observe(issues, registration, connection.AccountId);
            var sources = SelectSources(fresh, context.Sources.Select(item => item.Reference).ToArray());
            return await action(token, sources, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ReleaseGate();
        }
    }

    private async Task VerifyManifestAsync(string root, string revision, CancellationToken cancellationToken)
    {
        var current = await manifests.ReadAsync(root, cancellationToken).ConfigureAwait(false);
        if (current?.Revision == revision)
        {
            return;
        }

        throw new InvalidOperationException("The Workspace registration changed. Reopen the Workspace.");
    }

    private async Task<NativeRepository> VerifyRepositoryAsync(string root, ProjectRegistration registration, string token,
        CancellationToken cancellationToken)
    {
        var projectProvider = Provider(registration.Identity.Provider);
        var repository = await projectProvider
            .GetRepositoryAsync(registration.Identity.ApiBaseUri, registration.Identity.RepositoryId, token, cancellationToken)
            .ConfigureAwait(false);
        var checkout = WorkspacePaths.Resolve(root, registration.CheckoutPath);
        var inspected = await git.InspectAsync(root, checkout, cancellationToken).ConfigureAwait(false);
        var remote = inspected.Remotes.FirstOrDefault(item => item.Name == registration.RemoteName
            && ProviderEndpoints.MatchesRemoteHost(item, registration.Identity.Provider, registration.Identity.ApiBaseUri));
        if (repository.Id != registration.Identity.RepositoryId || !repository.HasIssues || remote is null)
        {
            throw new InvalidOperationException("The registered repository or checkout is no longer verified.");
        }

        var projectPath = ProviderEndpoints.ResolveRemoteProjectPath(
            remote, registration.Identity.Provider, registration.Identity.ApiBaseUri);
        var matched = await projectProvider
            .FindRepositoryAsync(registration.Identity.ApiBaseUri, projectPath, token, cancellationToken)
            .ConfigureAwait(false);
        if (matched.Id != repository.Id)
        {
            throw new InvalidOperationException("The registered repository or checkout is no longer verified.");
        }

        return repository;
    }

    private async Task<TaskBranchContext> ReadBranchAsync(string directory, RepositoryIdentity identity, string branch, string token,
        CancellationToken cancellationToken)
    {
        try
        {
            var revision = await Provider(identity.Provider)
                .GetTargetRevisionAsync(identity.ApiBaseUri, identity.RepositoryId, branch, token, cancellationToken)
                .ConfigureAwait(false);
            var guidance = await git.ReadGuidanceAsync(directory, branch, revision, cancellationToken).ConfigureAwait(false);
            return new(branch, revision, guidance);
        }
        catch (ProviderReadException exception) when (!exception.AuthorityInvalid && !exception.Transient)
        {
            return new(branch, "", new Dictionary<string, string>(), "The target branch cannot be verified.");
        }
        catch (InvalidOperationException exception) when (exception is not ProviderReadException)
        {
            return new(branch, "", new Dictionary<string, string>(), "Required committed guidance is unavailable for this target.");
        }
    }

    private static void SelectedSources(IssueObservation observation, IReadOnlyList<TaskIssueSelection> selection)
    {
        if (observation.State != IssueSyncState.Fresh)
        {
            throw new InvalidOperationException("Refresh the native Issues before preparing Tasks.");
        }

        SelectSources(observation.Issues, selection);
    }

    private static ObservedIssue[] SelectSources(IReadOnlyList<ObservedIssue> issues, IReadOnlyList<TaskIssueSelection> selection)
    {
        return selection.OrderBy(item => item.IssueId).Select(item => issues.SingleOrDefault(source =>
                source.Issue.Id == item.IssueId && source.Revision == item.Revision && source.IsCandidate)
            ?? throw new InvalidOperationException("A selected Issue is stale, unknown or no longer eligible. Refresh and select again."))
            .ToArray();
    }

    private static string Fingerprint(string token)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }

    private sealed class RefreshSlot : IDisposable
    {
        private readonly CancellationTokenSource _cancellation = new();

        public RefreshSlot(ProjectRegistration project)
        {
            Token = _cancellation.Token;
            Observation = new(project, null, Empty(IssueSyncState.Pending), null);
        }

        public CancellationToken Token { get; }

        public ProjectObservation Observation { get; set; }

        public DateTimeOffset Due { get; set; } = DateTimeOffset.MinValue;

        public Task? InFlight { get; set; }

        public string? CredentialFingerprint { get; set; }

        public void Dispose()
        {
            _cancellation.Cancel();
            _cancellation.Dispose();
        }
    }
}
