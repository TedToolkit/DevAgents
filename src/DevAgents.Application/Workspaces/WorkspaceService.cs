// -----------------------------------------------------------------------
// <copyright file="WorkspaceService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

using DevAgents.Application.Chat;
using DevAgents.Application.Connections;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Issues;
using DevAgents.Application.Projects;
using DevAgents.Application.Tasks;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Workspaces;

[Singleton]
public sealed partial class WorkspaceService(IWorkspaceManifestStore manifests, IHostCredentialStore credentials,
    IEnumerable<IProjectProvider> providers, IGitCheckoutInspector git, IWorkspaceHistoryStore history,
    ILogger<WorkspaceService> logger, IConnectionCatalogStore catalogStore, IWorkspaceCacheStore? cache = null,
    IManagedProjectStore? managedObjects = null, IGitHubDeviceAuthClient? githubDeviceAuth = null,
    ITaskProjectStore? catalogTasks = null, IOptions<WorkspaceServiceOptions>? workspaceOptions = null,
    IOptions<ProviderClientOptions>? providerOptions = null, IOptions<FileLockOptions>? fileLockOptions = null,
    TaskPreviewStore? taskPreviews = null, IProjectSetupStore? setupStore = null)
    : IWorkspaceService, IDisposable
{
    private readonly WorkspaceServiceOptions _workspaceOptions = workspaceOptions?.Value ?? new();

    private readonly FileLockOptions _fileLockOptions = fileLockOptions?.Value ?? new();

    private readonly ProviderClientOptions _providerOptions = providerOptions?.Value ?? new();

    private readonly ConnectionService _connections = new(catalogStore, credentials, providers, githubDeviceAuth,
        providerOptions?.Value, fileLockOptions?.Value);

    private readonly SemaphoreSlim _gate = new(1);

    private readonly SemaphoreSlim _refreshConcurrency = CreateConcurrencyGate(
        (workspaceOptions?.Value ?? new()).MaxRefreshConcurrency);

    private readonly SemaphoreSlim _metadataConcurrency = CreateConcurrencyGate(
        (workspaceOptions?.Value ?? new()).MaxMetadataConcurrency);

    private readonly SemaphoreSlim _avatarConcurrency = CreateConcurrencyGate(
        (workspaceOptions?.Value ?? new()).MaxAvatarConcurrency);

    private static SemaphoreSlim CreateConcurrencyGate(int count)
    {
        var bounded = Math.Max(1, count);
        return new(bounded, bounded);
    }

    private readonly Dictionary<RepositoryIdentity, RefreshSlot> _slots = [];

    private readonly HashSet<Guid> _connected = [];

    private readonly HashSet<Guid> _sessionOnly = [];

    private readonly HashSet<Task> _flights = [];

    private ConcurrentDictionary<(Guid ConnectionId, Guid CredentialId), string> _invalidCredentials = [];

    private ConcurrentDictionary<(Guid CredentialId, string Url), Lazy<Task<string?>>> _issueAvatarReads = [];

    private ConcurrentDictionary<(Guid CredentialId, string Path), GroupAvatarRead> _groupAvatarReads = [];

    private ConcurrentDictionary<AccountVerificationKey, Lazy<Task<AccountVerification>>> _accountVerificationReads = [];

    private ConnectionCatalog _catalog = ConnectionCatalog.Empty();

    private CancellationTokenSource? _workspaceCancellation;

    private Task? _attachmentFlight;

    private bool _attachmentRequested;

    private DateTimeOffset _nextAttachmentAttempt;

    private WorkspaceDocument? _document;

    private string? _root;

    private IReadOnlyList<GitCheckout> _discovered = [];

    private bool _isDiscovering;

    private WorkspaceState _state = new(null, null, [], [], []);

    public WorkspaceState State
    {
        get
        {
            return Volatile.Read(ref _state);
        }
    }

    public event EventHandler? StateChanged;

    public Task OpenAsync(string root, CancellationToken cancellationToken)
    {
        return OpenCoreAsync(root, true, cancellationToken);
    }

    internal Task OpenCatalogAsync(string root, in CancellationToken cancellationToken, bool honorCachedInterval = false,
        WorkspaceCatalogPreview? directory = null)
    {
        return OpenCoreAsync(root, false, cancellationToken, honorCachedInterval, directory);
    }

    private async Task OpenCoreAsync(string root, bool remember, CancellationToken cancellationToken, bool honorCachedInterval = false,
        WorkspaceCatalogPreview? directory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        root = WorkspacePaths.Resolve(Path.GetFullPath(root), ".");
        if (!Directory.Exists(root))
        {
            LogWorkspaceMissing();
            throw new DirectoryNotFoundException("Choose an existing workspace folder.");
        }

        root = await git.ResolveWorkspaceRootAsync(root, cancellationToken).ConfigureAwait(false);
        await ReloadScopeOverridesAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Reset();
            _root = root;
            _workspaceCancellation = new();
            using var openingCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,
                _workspaceCancellation.Token);
            _isDiscovering = true;
            Publish();
            var progress = new DiscoveryProgress(checkout =>
            {
                if (_discovered.Contains(checkout))
                {
                    return;
                }

                _discovered = [.. _discovered.Where(item => item.RelativePath != checkout.RelativePath), checkout,];
                Publish();
            });
            if (remember || directory is not null)
            {
                await LoadStartupPreviewAsync(root, progress, directory, openingCancellation.Token).ConfigureAwait(false);
            }

            var document = await OpenProjectionAsync(root, openingCancellation.Token, progress).ConfigureAwait(false);
            _document = document;
            _discovered = document.Checkouts;
            await InitializeSlotsAsync(document.Manifest.Projects, openingCancellation.Token).ConfigureAwait(false);
            if (honorCachedInterval)
            {
                foreach (var slot in _slots.Values.Where(item => item.Observation.Issues.FinishedAt is not null
                    && item.Observation.Issues.State != IssueSyncState.Disconnected))
                {
                    var issues = slot.Observation.Issues;
                    slot.Due = issues.FinishedAt!.Value.AddSeconds(EffectiveInterval(slot.Observation.Registration));
                    if (issues.RetryAt > slot.Due)
                    {
                        slot.Due = issues.RetryAt.Value;
                    }

                    if (slot.Due > DateTimeOffset.UtcNow && issues is { State: IssueSyncState.Stale, Diagnostic: null, })
                    {
                        slot.Observation = slot.Observation with { Issues = Reevaluate(issues with { State = IssueSyncState.Fresh, }), };
                    }
                }
            }

            _isDiscovering = false;
            Publish();
            _ = ScheduleAttachmentAsync(document.Manifest);

            LogWorkspaceOpened(document.Manifest.Projects.Count, _discovered.Count);
        }
        catch (Exception exception)
        {
            Reset();
            Publish();
            if (exception is not OperationCanceledException)
            {
                LogWorkspaceOpenFailed(exception.GetType().Name);
            }

            throw;
        }
        finally
        {
            ReleaseGate();
        }

        if (remember)
        {
            try
            {
                await history.RememberAsync(root, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                // Recent history is optional; workspace registration is already durable.
                LogWorkspaceHistoryFailed(exception.GetType().Name);
            }
        }

        await ApplyInheritedConnectionsAsync(root, false, cancellationToken).ConfigureAwait(false);
        await ScheduleDueAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<WorkspaceDocument> OpenProjectionAsync(string root, CancellationToken cancellationToken,
        IProgress<GitCheckout>? progress = null)
    {
        var document = progress is null
            ? await manifests.OpenAsync(root, cancellationToken).ConfigureAwait(false)
            : await manifests.OpenAsync(root, progress, cancellationToken).ConfigureAwait(false);
        foreach (var connection in document.LegacyConnections)
        {
            await _connections.ImportLegacyAsync(connection, cancellationToken).ConfigureAwait(false);
        }

        return document;
    }

    private async Task LoadStartupPreviewAsync(string root, IProgress<GitCheckout> progress, WorkspaceCatalogPreview? directory,
        CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<ProjectRegistration> projects;
            if (directory is not null)
            {
                _discovered = directory.Checkouts;
                projects = directory.Projects.Select(item => item.Project.Registration).ToArray();
            }
            else
            {
                if (await manifests.PreviewAsync(root, progress, cancellationToken).ConfigureAwait(false) is not { } preview)
                {
                    return;
                }

                _discovered = preview.Checkouts;
                projects = preview.Manifest.Projects;
            }

            Publish();
            if (projects.Count == 0)
            {
                return;
            }

            await InitializeSlotsAsync(projects, cancellationToken, true).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException
            or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            // The authoritative discovery pass still runs if a local preview cannot be read.
        }
    }

    private async Task InitializeSlotsAsync(IReadOnlyList<ProjectRegistration> projects, CancellationToken cancellationToken,
        bool startupPreview = false)
    {
        var authority = await WaitForCatalogClaimAsync(cancellationToken).ConfigureAwait(false);
        ConnectionCatalog? snapshot;
        await using (var authorityLifetime = ((IAsyncDisposable?)authority ?? Stream.Null).ConfigureAwait(false))
        {
            snapshot = authority?.Catalog;
            await ReloadCatalogAsync(cancellationToken, true, tolerateUnavailable: true).ConfigureAwait(false);
        }

        var previews = _slots.Values.Where(slot => slot.Observation.IsStartupPreview && slot.CredentialId is not null)
            .ToDictionary(slot => slot.Observation.Registration.Identity,
                slot => (slot.Observation, slot.CredentialId));
        foreach (var slot in _slots.Values)
        {
            slot.Dispose();
        }

        _slots.Clear();
        var cacheReads = new List<(RefreshSlot Slot, CatalogConnection Connection)>();
        foreach (var project in projects)
        {
            var connection = BoundConnection(project);
            var slot = new RefreshSlot(project, _workspaceCancellation?.Token ?? CancellationToken.None);
            _slots.Add(project.Identity, slot);
            if (connection is null || !_connected.Contains(project.ConnectionId))
            {
                Disconnect(slot);
            }
            else if (snapshot is not null && ConnectionService.Matches(snapshot, connection))
            {
                if (!startupPreview && previews.TryGetValue(project.Identity, out var preview)
                    && preview.Observation.Registration == project && preview.CredentialId == connection.CredentialId)
                {
                    slot.Observation = preview.Observation with { IsStartupPreview = false, };
                    slot.CredentialId = connection.CredentialId;
                }
                else
                {
                    cacheReads.Add((slot, connection));
                }
            }

            if (startupPreview)
            {
                slot.Observation = slot.Observation with { IsStartupPreview = true, };
            }
        }

        Publish();
        var publicationGate = new object();
        var anyCacheApplied = false;
        var options = new ParallelOptions()
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = _workspaceOptions.ResolveParallelism(),
        };
        await Parallel.ForEachAsync(cacheReads, options, async (read, token) =>
        {
            var project = read.Slot.Observation.Registration;
            var entry = await ReadCacheSafeAsync(_root!, project, read.Connection.CredentialId, token, startupPreview)
                .ConfigureAwait(false);
            if (entry is null || snapshot is null || !ConnectionService.Matches(snapshot, read.Connection))
            {
                return;
            }

            var staleIssues = entry.Issues.State == IssueSyncState.Fresh
                ? entry.Issues with { State = IssueSyncState.Stale, }
                : entry.Issues;
            staleIssues = staleIssues with { Issues = staleIssues.Issues.Where(issue => issue.Issue.IsOpen).ToArray(), };
            lock (publicationGate)
            {
                read.Slot.Observation = new(project, entry.Guidance, Reevaluate(staleIssues), entry.Diagnostic)
                { Presentation = entry.Presentation, IsStartupPreview = startupPreview, Setup = entry.Setup, };
                read.Slot.CredentialId = read.Connection.CredentialId;
                anyCacheApplied = true;
            }
        }).ConfigureAwait(false);
        if (!anyCacheApplied)
        {
            return;
        }

        Publish();
    }

    private async Task<IConnectionCatalogClaim?> WaitForCatalogClaimAsync(CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow.Add(_fileLockOptions.LockTimeout);
        while (!cancellationToken.IsCancellationRequested)
        {
            var claim = await _connections.TryClaimAsync(cancellationToken).ConfigureAwait(false);
            if (claim is not null || DateTimeOffset.UtcNow >= deadline)
            {
                return claim;
            }

            try
            {
                _ = await _connections.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return null;
            }

            await Task.Delay(_fileLockOptions.LockRetryDelay, cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return null;
    }

    public Task<IReadOnlyList<RecentWorkspace>> ReadRecentWorkspacesAsync(CancellationToken cancellationToken)
    {
        return history.ReadAsync(cancellationToken);
    }

    public Task ForgetRecentWorkspaceAsync(string path, CancellationToken cancellationToken)
    {
        return history.ForgetAsync(path, cancellationToken);
    }

    public Task RenameRecentWorkspaceAsync(string path, string name, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return history.RenameAsync(path, name.Trim(), cancellationToken);
    }

    public async Task DiscoverAsync(CancellationToken cancellationToken)
    {
        Task attach;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _ = RequireManifest();
            _document = await OpenProjectionAsync(_root!, cancellationToken).ConfigureAwait(false);
            _discovered = _document.Checkouts;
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

            await ReloadCatalogAsync(cancellationToken).ConfigureAwait(false);
            Publish();
            attach = ScheduleAttachmentAsync(manifest);
        }
        finally
        {
            ReleaseGate();
        }

        await attach.WaitAsync(cancellationToken).ConfigureAwait(false);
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
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (_workspaceCancellation is { } lifetime)
            {
                await lifetime.CancelAsync().ConfigureAwait(false);
            }
        }
        catch (ObjectDisposedException)
        {
            // A concurrent workspace replacement already canceled its lifetime.
        }

        Task[] pending;
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            lock (_flights)
            {
                pending = _flights.Where(task => !task.IsCompleted).ToArray();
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

    public async Task LoadConnectionsAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await ReloadCatalogAsync(cancellationToken, true).ConfigureAwait(false);
            var missing = _catalog.Connections.Where(item => item.Profile is null && _connected.Contains(item.Id)).ToArray();
            if (missing.Length > 0)
            {
                TrackFlight(HydrateProfilesAsync(missing, cancellationToken));
            }
        }
        finally
        {
            ReleaseGate();
        }
    }

    private async Task HydrateProfilesAsync(CatalogConnection[] connections, CancellationToken cancellationToken)
    {
        try
        {
            foreach (var connection in connections)
            {
                try
                {
                    if (!await _connections.HydrateProfileAsync(connection, cancellationToken).ConfigureAwait(false))
                    {
                        continue;
                    }

                    await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        await ReloadCatalogAsync(cancellationToken, tolerateUnavailable: true).ConfigureAwait(false);
                    }
                    finally
                    {
                        ReleaseGate();
                    }
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException
                    or InvalidOperationException)
                {
                    // A saved connection remains available even when its optional profile cannot be refreshed.
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The application is shutting down.
        }
    }

    public Task RenameConnectionAsync(Guid id, string displayName, CancellationToken cancellationToken)
    {
        return ChangeConnectionsAsync(() => _connections.RenameAsync(id, displayName, cancellationToken), cancellationToken);
    }

    public Task RemoveConnectionAsync(Guid id, CancellationToken cancellationToken)
    {
        return ChangeConnectionsAsync(() => _connections.RemoveAsync(id, cancellationToken), cancellationToken);
    }

    public bool IsCompatibleConnection(GitRemote remote, ProviderConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return ProviderEndpoints.MatchesRemoteHost(remote, connection.Provider, connection.ApiBaseUri);
    }

    public async Task SignInWithGitHubAsync(IProgress<GitHubDeviceSignInChallenge> challenge, bool allowSessionOnly, Guid? reconnect,
        string? displayName, CancellationToken cancellationToken, bool deferSynchronization = false)
    {
        ArgumentNullException.ThrowIfNull(challenge);
        if (githubDeviceAuth?.IsConfigured != true)
        {
            throw new InvalidOperationException("GitHub browser sign-in is not configured.");
        }

        var credential = await githubDeviceAuth.SignInAsync(challenge, cancellationToken).ConfigureAwait(false);
        await ConnectCoreAsync(credential, allowSessionOnly, reconnect, cancellationToken, provider: RepositoryPlatform.GitHub,
            displayName: displayName, deferSynchronization: deferSynchronization).ConfigureAwait(false);
    }

    private async Task ChangeConnectionsAsync(Func<Task> change, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await change().ConfigureAwait(false);
            await ReloadCatalogAsync(cancellationToken, true).ConfigureAwait(false);
            if (_document is { } document)
            {
                _ = ScheduleAttachmentAsync(document.Manifest);
            }
        }
        finally
        {
            ReleaseGate();
        }
    }

    public Task ConnectAsync(string token, bool allowSessionOnly, Guid? reconnect, CancellationToken cancellationToken,
        WorkspaceRemoteSelection? selection = null, RepositoryPlatform provider = RepositoryPlatform.GitHub,
        string? serverAddress = null, string? displayName = null, bool deferSynchronization = false)
    {
        return ConnectCoreAsync(new(token, false), allowSessionOnly, reconnect, cancellationToken,
            selection, provider, serverAddress, displayName, deferSynchronization);
    }

    private async Task ConnectCoreAsync(HostCredential credential, bool allowSessionOnly, Guid? reconnect,
        CancellationToken cancellationToken, WorkspaceRemoteSelection? selection = null,
        RepositoryPlatform provider = RepositoryPlatform.GitHub, string? serverAddress = null, string? displayName = null,
        bool deferSynchronization = false)
    {
        var attachment = Task.CompletedTask;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (selection is not null && (selection.Root != _root
                || _discovered.All(item => item.RelativePath != selection.RelativePath)))
            {
                throw new InvalidOperationException("The selected workspace or Git checkout changed.");
            }

            var (connection, project) = await _connections.ConnectAsync(credential, allowSessionOnly, reconnect, provider, serverAddress,
                displayName, selection is null ? null : candidate =>
                    PrepareSelectedProjectAsync(selection, candidate, credential.Token, cancellationToken),
                cancellationToken).ConfigureAwait(false);
            await ReloadCatalogAsync(cancellationToken, true).ConfigureAwait(false);

            if (project is not null)
            {
                var authority = await RequireCurrentConnectionAsync(connection, cancellationToken).ConfigureAwait(false);
                await using var authorityLifetime = authority.ConfigureAwait(false);
                var manifest = RequireManifest();
                await SaveAsync(manifest with { Projects = [.. manifest.Projects, project,], }, cancellationToken).ConfigureAwait(false);
                ReplaceSlot(project);
                _ = ScheduleAttachmentAsync(RequireManifest(), connection);
            }
            else if (_document is not null)
            {
                attachment = ScheduleAttachmentAsync(RequireManifest(), connection);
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

        if (selection is not null || deferSynchronization)
        {
            await ScheduleDueAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await attachment.WaitAsync(cancellationToken).ConfigureAwait(false);
            await RefreshDueAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task ConfigureRemoteAsync(string root, string relativePath, RepositoryPlatform provider, string address,
        CancellationToken cancellationToken)
    {
        Task attachment;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var manifest = RequireManifest();
            await ReloadCatalogAsync(cancellationToken).ConfigureAwait(false);
            if (root != _root || _discovered.All(item => item.RelativePath != relativePath)
                || manifest.Projects.Any(project => project.CheckoutPath == relativePath))
            {
                throw new InvalidOperationException("Select a discovered, unlinked Git checkout.");
            }

            var checkout = WorkspacePaths.Resolve(_root!, relativePath);
            var inspected = await git.ConfigureRemoteAsync(_root!, checkout, provider, address, cancellationToken).ConfigureAwait(false);
            UpdateDiscovered(inspected);
            attachment = ScheduleAttachmentAsync(manifest);
        }
        finally
        {
            ReleaseGate();
        }

        await attachment.WaitAsync(cancellationToken).ConfigureAwait(false);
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
            await ReloadCatalogAsync(cancellationToken).ConfigureAwait(false);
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
                ? CreateRegistration(identity, connection, repository, inspected.RelativePath, remoteName)
                : existing with { CheckoutPath = inspected.RelativePath, RemoteName = remoteName, };
            var authority = await RequireCurrentConnectionAsync(connection, cancellationToken).ConfigureAwait(false);
            await using var authorityLifetime = authority.ConfigureAwait(false);
            _ = await RequireClaimedCredentialAsync(connection, token, cancellationToken).ConfigureAwait(false);
            await SaveAsync(manifest with { Projects = [.. manifest.Projects.Where(item => item.Identity != identity), project,], },
                cancellationToken).ConfigureAwait(false);
            ReplaceSlot(project);
            SeedPresentation(_slots[identity], connection, repository, token);
            Publish();
            LogProjectRegistered(identity.RepositoryId);
            _ = ScheduleAttachmentAsync(RequireManifest(), connection);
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
        }
        finally
        {
            ReleaseGate();
        }
    }

    public Task UpdateSettingsAsync(ProjectRegistration registration, CancellationToken cancellationToken)
    {
        return UpdateSettingsCoreAsync(registration, null, cancellationToken);
    }

    public async Task<ProjectSetupObservation> SaveProjectSetupAsync(RepositoryIdentity identity,
        ProjectSetupConfiguration configuration, CancellationToken cancellationToken, string? branch = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (setupStore is null)
        {
            throw new InvalidOperationException("Project setup storage is unavailable.");
        }

        string checkout;
        ProjectRegistration registration;
        ProjectSetupObservation? existingSetup;
        string? knownRevision;
        string? knownGuidanceBranch;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireManifest();
            registration = Project(identity);
            checkout = WorkspacePaths.Resolve(_root!, registration.CheckoutPath);
            var currentSlot = _slots.TryGetValue(identity, out var slot) ? slot : null;
            existingSetup = currentSlot?.Observation.Setup;
            knownRevision = currentSlot?.Observation.Guidance?.Revision;
            knownGuidanceBranch = currentSlot?.Observation.Guidance?.Branch;
        }
        finally
        {
            ReleaseGate();
        }

        await setupStore.WriteAsync(checkout, configuration, cancellationToken).ConfigureAwait(false);
        var saved = await setupStore.ReadAsync(checkout, cancellationToken).ConfigureAwait(false) ?? configuration;
        var defaultBranch = !string.IsNullOrWhiteSpace(registration.LastKnownDefaultBranch)
            ? registration.LastKnownDefaultBranch
            : existingSetup?.Branch ?? "";
        var defaultRevision = "";
        if (string.Equals(existingSetup?.Branch, defaultBranch, StringComparison.Ordinal))
        {
            defaultRevision = existingSetup?.Revision ?? "";
        }
        else if (string.Equals(knownGuidanceBranch, defaultBranch, StringComparison.Ordinal))
        {
            defaultRevision = knownRevision ?? "";
        }

        var defaultInspected = await git.InspectProjectSetupAsync(checkout, defaultBranch, defaultRevision, saved,
            cancellationToken, defaultBranch, registration.RemoteName).ConfigureAwait(false);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_root is not null && _slots.TryGetValue(identity, out var slot))
            {
                slot.Observation = slot.Observation with { Setup = defaultInspected, };
                Publish();
                ScheduleCacheWrite(slot);
            }
        }
        finally
        {
            ReleaseGate();
        }

        var requestedBranch = string.IsNullOrWhiteSpace(branch) ? defaultBranch : branch.Trim();
        if (!string.Equals(requestedBranch, defaultBranch, StringComparison.Ordinal))
        {
            return await InspectProjectSetupBranchAsync(identity, requestedBranch, cancellationToken).ConfigureAwait(false);
        }

        return defaultInspected;
    }

    public async Task<ProjectSetupObservation> InspectProjectSetupBranchAsync(RepositoryIdentity identity, string branch,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (setupStore is null)
        {
            throw new InvalidOperationException("Project setup storage is unavailable.");
        }

        string checkout;
        ProjectRegistration registration;
        CatalogConnection connection;
        ProjectSetupObservation? existingSetup;
        string? knownRevision;
        string? knownGuidanceBranch;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireManifest();
            registration = Project(identity);
            connection = Connection(registration.ConnectionId);
            checkout = WorkspacePaths.Resolve(_root!, registration.CheckoutPath);
            var currentSlot = _slots.TryGetValue(identity, out var slot) ? slot : null;
            existingSetup = currentSlot?.Observation.Setup;
            knownRevision = currentSlot?.Observation.Guidance?.Revision;
            knownGuidanceBranch = currentSlot?.Observation.Guidance?.Branch;
        }
        finally
        {
            ReleaseGate();
        }

        var saved = await setupStore.ReadAsync(checkout, cancellationToken).ConfigureAwait(false);
        var defaultBranch = !string.IsNullOrWhiteSpace(registration.LastKnownDefaultBranch)
            ? registration.LastKnownDefaultBranch
            : existingSetup?.DefaultBranch ?? existingSetup?.Branch ?? "";
        var targetBranch = string.IsNullOrWhiteSpace(branch) ? defaultBranch : branch.Trim();

        if (string.Equals(targetBranch, defaultBranch, StringComparison.Ordinal))
        {
            var defaultRevision = "";
            if (string.Equals(existingSetup?.Branch, defaultBranch, StringComparison.Ordinal))
            {
                defaultRevision = existingSetup?.Revision ?? "";
            }
            else if (string.Equals(knownGuidanceBranch, defaultBranch, StringComparison.Ordinal))
            {
                defaultRevision = knownRevision ?? "";
            }

            return await git.InspectProjectSetupAsync(checkout, targetBranch, defaultRevision, saved,
                cancellationToken, defaultBranch, registration.RemoteName).ConfigureAwait(false);
        }

        string? remoteRevision = null;
        var secret = await _connections.ReadCredentialAsync(connection, cancellationToken).ConfigureAwait(false);
        if (secret?.Token is { Length: > 0, } token)
        {
            try
            {
                remoteRevision = await Provider(identity.Provider)
                    .GetTargetRevisionAsync(identity.ApiBaseUri, identity.RepositoryId, targetBranch, token, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (ProviderReadException exception) when (!exception.AuthorityInvalid && !exception.Transient)
            {
                remoteRevision = null;
            }
            catch (InvalidOperationException exception) when (exception is not ProviderReadException)
            {
                remoteRevision = null;
            }

            if (!string.IsNullOrWhiteSpace(remoteRevision))
            {
                var remoteInspected = await git.InspectProjectSetupAsync(checkout, targetBranch, remoteRevision, saved,
                    cancellationToken, defaultBranch, registration.RemoteName).ConfigureAwait(false);
                if (!remoteInspected.RevisionAvailable && !string.IsNullOrWhiteSpace(registration.LastKnownFullName))
                {
                    var fetchUri = ProviderEndpoints.RepositoryFetchUri(identity, registration.LastKnownFullName);
                    if (await git.FetchRevisionAsync(checkout, fetchUri, remoteRevision, identity.Provider, token, cancellationToken)
                        .ConfigureAwait(false))
                    {
                        remoteInspected = await git.InspectProjectSetupAsync(checkout, targetBranch, remoteRevision, saved,
                            cancellationToken, defaultBranch, registration.RemoteName).ConfigureAwait(false);
                    }
                }

                return remoteInspected;
            }
        }

        var localRevision = await git.ResolveLocalBranchRevisionAsync(checkout, targetBranch, registration.RemoteName,
            cancellationToken).ConfigureAwait(false);
        return await git.InspectProjectSetupAsync(checkout, targetBranch, localRevision ?? "", saved,
            cancellationToken, defaultBranch, registration.RemoteName).ConfigureAwait(false);
    }

    public async Task<ProjectSetupConfiguration> DetectProjectSetupAsync(RepositoryIdentity identity,
        CancellationToken cancellationToken)
    {
        string checkout;
        string revision;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireManifest();
            var registration = Project(identity);
            checkout = WorkspacePaths.Resolve(_root!, registration.CheckoutPath);
            revision = _slots.TryGetValue(identity, out var slot)
                ? slot.Observation.Setup?.Revision ?? slot.Observation.Guidance?.Revision ?? ""
                : "";
        }
        finally
        {
            ReleaseGate();
        }

        return await git.DetectProjectSetupAsync(checkout, revision, cancellationToken).ConfigureAwait(false);
    }

    private async Task UpdateSettingsCoreAsync(ProjectRegistration registration, string? expectedRoot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(registration);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var manifest = RequireManifest();
            var old = Project(registration.Identity);
            if (expectedRoot is not null && (_root != expectedRoot || old.ProjectStateId != registration.ProjectStateId))
            {
                throw new InvalidOperationException("The selected Workspace or Project changed.");
            }

            await ReloadCatalogAsync(cancellationToken).ConfigureAwait(false);
            var connection = Connection(registration.ConnectionId);
            if (connection.Provider != old.Identity.Provider || connection.ApiBaseUri != old.Identity.ApiBaseUri
                || registration.ConnectionAccountId != connection.AccountId)
            {
                throw new InvalidOperationException("Explicitly select a Connection for this repository provider, server and account.");
            }

            var changed = old with
            {
                ConnectionId = registration.ConnectionId,
                ConnectionAccountId = registration.ConnectionAccountId,
                TargetBranchOverride = null,
                Intake = IssueIntakeRule.Default,
                IssueSyncIntervalSeconds = registration.IssueSyncIntervalSeconds,
            };
            var projectProvider = Provider(old.Identity.Provider);
            var bindingChanged = old.ConnectionId != changed.ConnectionId || old.ConnectionAccountId != changed.ConnectionAccountId;
            NativeRepository? verifiedRepository = null;
            string? verifiedToken = null;
            if (bindingChanged)
            {
                verifiedToken = await GetVerifiedTokenAsync(connection, cancellationToken).ConfigureAwait(false);
                verifiedRepository = await projectProvider
                    .GetRepositoryAsync(old.Identity.ApiBaseUri, old.Identity.RepositoryId, verifiedToken, cancellationToken)
                    .ConfigureAwait(false);
                if (verifiedRepository.Id != old.Identity.RepositoryId)
                {
                    throw new InvalidOperationException("The new connection cannot verify the registered repository.");
                }
            }

            var authority = await RequireCurrentConnectionAsync(connection, cancellationToken).ConfigureAwait(false);
            await using var authorityLifetime = authority.ConfigureAwait(false);
            if (verifiedToken is not null)
            {
                _ = await RequireClaimedCredentialAsync(connection, verifiedToken, cancellationToken).ConfigureAwait(false);
            }

            await SaveAsync(manifest with
            {
                Projects = manifest.Projects.Select(item => item.Identity == old.Identity ? changed : item).ToArray(),
            },
                cancellationToken).ConfigureAwait(false);
            if (bindingChanged || old.TargetBranchOverride != changed.TargetBranchOverride)
            {
                var previousPresentation = _slots[old.Identity].Observation.Presentation;
                ReplaceSlot(changed);
                var slot = _slots[old.Identity];
                var presentation = verifiedRepository is null ? previousPresentation
                    : new ProjectPresentation(verifiedRepository.Description, verifiedRepository.AvatarUrl, null);
                slot.Observation = slot.Observation with { Presentation = presentation, };
            }
            else
            {
                var slot = _slots[old.Identity];
                var issues = slot.Observation.Issues;
                slot.Observation = slot.Observation with
                {
                    Registration = changed,
                    Issues = Reevaluate(issues),
                };
                slot.Due = (issues.FinishedAt ?? DateTimeOffset.UtcNow).AddSeconds(EffectiveInterval(changed));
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
            await ReloadCatalogAsync(cancellationToken).ConfigureAwait(false);
            if (!_slots.TryGetValue(identity, out var slot))
            {
                return;
            }

            refresh = StartRefreshAsync(slot, DateTimeOffset.UtcNow, refreshPresentation: true);
        }
        finally
        {
            ReleaseGate();
        }

        await refresh.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RefreshIfDueAsync(RepositoryIdentity identity, CancellationToken cancellationToken)
    {
        Task refresh;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_slots.TryGetValue(identity, out var slot) || !_connected.Contains(slot.Observation.Registration.ConnectionId)
                || slot.Due > DateTimeOffset.UtcNow)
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
            await ReloadCatalogAsync(cancellationToken, tolerateUnavailable: true).ConfigureAwait(false);
            var now = DateTimeOffset.UtcNow;
            if (_document is { } document && _attachmentFlight is not { IsCompleted: false, } && _nextAttachmentAttempt <= now)
            {
                _ = ScheduleAttachmentAsync(document.Manifest);
            }

            return _slots.Values.Where(slot => slot.Due <= now && !slot.DeferContent
                && _connected.Contains(slot.Observation.Registration.ConnectionId))
                .Select(slot => StartRefreshAsync(slot, now)).ToArray();
        }
        finally
        {
            ReleaseGate();
        }
    }

    public async Task MonitorAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_workspaceOptions.SchedulerTickInterval);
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
        _catalogLifetime.Cancel();
        Reset();
        _refreshConcurrency.Dispose();
        _metadataConcurrency.Dispose();
        _avatarConcurrency.Dispose();
        _catalogSyncGate.Dispose();
        _catalogLifetime.Dispose();
        _gate.Dispose();
    }

    private Task StartRefreshAsync(RefreshSlot slot, in DateTimeOffset now, bool refreshPresentation = false)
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
        var connection = BoundConnection(project);
        if (connection is null || InvalidCredentialDiagnostic(connection) is not null)
        {
            Disconnect(slot);
            Publish();
            return Task.CompletedTask;
        }

        var issues = slot.Observation.Issues;
        if (issues.State == IssueSyncState.Fresh && slot.Due <= now)
        {
            issues = Reevaluate(issues with { State = IssueSyncState.Stale, });
        }

        slot.Observation = slot.Observation with { IsRefreshing = true, Issues = issues, };
        Publish();
        slot.InFlight = RefreshWithIndicatorAsync(slot, _root!, project, connection, now, refreshPresentation);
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

    private async Task RefreshWithIndicatorAsync(RefreshSlot slot, string root, ProjectRegistration project, CatalogConnection connection,
        DateTimeOffset startedAt, bool refreshPresentation)
    {
        try
        {
            await RefreshCoreAsync(slot, root, project, connection, startedAt, refreshPresentation).ConfigureAwait(false);
        }
        finally
        {
            if (slot.Observation.IsRefreshing)
            {
                await ClearRefreshIndicatorAsync(slot, project.Identity).ConfigureAwait(false);
            }
        }
    }

    private async Task ClearRefreshIndicatorAsync(RefreshSlot slot, RepositoryIdentity identity)
    {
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
            if (!_slots.TryGetValue(identity, out var current) || !ReferenceEquals(current, slot) || !slot.Observation.IsRefreshing)
            {
                return;
            }

            slot.Observation = slot.Observation with { IsRefreshing = false, };
            Publish();
        }
        finally
        {
            ReleaseGate();
        }
    }

    private async Task<NativeAccount> VerifyRefreshAccountAsync(
        ConcurrentDictionary<AccountVerificationKey, Lazy<Task<AccountVerification>>> reads, CatalogConnection connection,
        string token, string fingerprint, CancellationToken workspaceToken, CancellationToken cancellationToken)
    {
        var key = new AccountVerificationKey(connection.Id, connection.CredentialId, fingerprint);
        while (true)
        {
            var read = reads.GetOrAdd(key, _ => new(async () =>
            {
                var account = await Provider(connection.Provider).VerifyAccountAsync(connection.ApiBaseUri, token, workspaceToken)
                    .ConfigureAwait(false);
                return new(account, DateTimeOffset.UtcNow);
            }));
            var flight = read.Value;
            TrackFlight(ObserveAccountVerificationAsync(flight));
            try
            {
                var verified = await flight.WaitAsync(cancellationToken).ConfigureAwait(false);
                if (verified.VerifiedAt.Add(_workspaceOptions.AccountVerificationCacheDuration) > DateTimeOffset.UtcNow)
                {
                    return verified.Account;
                }
            }
            catch
            {
                if (flight.IsFaulted || flight.IsCanceled)
                {
                    reads.TryRemove(new KeyValuePair<AccountVerificationKey, Lazy<Task<AccountVerification>>>(key, read));
                }

                throw;
            }

            reads.TryRemove(new KeyValuePair<AccountVerificationKey, Lazy<Task<AccountVerification>>>(key, read));
        }
    }

    private static async Task ObserveAccountVerificationAsync(Task flight)
    {
        try
        {
            await flight.ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is ProviderReadException or OperationCanceledException or HttpRequestException
            or IOException or TimeoutException)
        {
            // The consuming refresh reports verification failures. Closing a workspace only drains the shared read.
        }
    }

    private async Task RefreshCoreAsync(RefreshSlot slot, string root, ProjectRegistration project, CatalogConnection connection,
        DateTimeOffset startedAt, bool refreshPresentation)
    {
        var cancellationToken = slot.Token;
        var verificationReads = _accountVerificationReads;
        var workspaceToken = _workspaceCancellation?.Token ?? cancellationToken;
        NativeRepository? repository = null;
        GuidanceObservation? guidance = null;
        ProjectSetupObservation? setup = null;
        string? localDiagnostic = null;
        IssueObservation observation;
        var prior = slot.Observation.Issues;
        var verified = false;
        var invalidAuthority = false;
        HostCredential? secret = null;
        string? token = null;
        string? fingerprint = null;
        var sessionOnly = false;
        var acquired = false;
        var metadataAcquired = false;
        var completedProviderRead = false;
        var providerName = ProviderDisplayName(connection.Provider);
        try
        {
            await _metadataConcurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
            metadataAcquired = true;
            secret = await _connections.ReadUsableCredentialAsync(connection, cancellationToken).ConfigureAwait(false);
            token = secret?.Token;
            sessionOnly = secret?.SessionOnly == true;
            if (string.IsNullOrWhiteSpace(token))
            {
                throw new ProviderReadException($"Reconnect the {providerName} account.", true, false);
            }

            fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
            if (!await CheckCredentialGenerationAsync(slot, connection, fingerprint, secret!.RefreshToken is not null, cancellationToken)
                    .ConfigureAwait(false))
            {
                return;
            }

            var projectProvider = Provider(project.Identity.Provider);
            var initialMetadataRead = slot.Repository is null;
            var cachedRepository = !refreshPresentation && slot.MetadataAt.Add(_workspaceOptions.MetadataCacheDuration) > startedAt
                && slot.MetadataFingerprint == fingerprint ? slot.Repository : null;
            if (cachedRepository is null || slot.MetadataAt.Add(_workspaceOptions.MetadataMinimumRefreshInterval) <= startedAt)
            {
                var account = refreshPresentation
                    ? await projectProvider.VerifyAccountAsync(connection.ApiBaseUri, token, cancellationToken).ConfigureAwait(false)
                    : await VerifyRefreshAccountAsync(verificationReads, connection, token, fingerprint, workspaceToken, cancellationToken)
                        .ConfigureAwait(false);
                if (account.Id != connection.AccountId)
                {
                    throw new ProviderReadException("The credential belongs to another account. Reconnect.", true, false);
                }
            }

            verified = true;
            repository = cachedRepository ?? await projectProvider
                .GetRepositoryAsync(project.Identity.ApiBaseUri, project.Identity.RepositoryId, token, cancellationToken)
                .ConfigureAwait(false);
            if (repository.Id != project.Identity.RepositoryId)
            {
                throw new ProviderReadException($"{providerName} returned a different repository identity.", true, false);
            }

            if (cachedRepository is null)
            {
                slot.Repository = repository;
                slot.MetadataAt = DateTimeOffset.UtcNow;
                slot.MetadataFingerprint = fingerprint;
            }

            var previousPresentation = slot.Observation.Presentation;
            var avatar = previousPresentation?.AvatarUrl == repository.AvatarUrl ? previousPresentation?.Avatar : null;
            var groupAvatars = previousPresentation?.GroupAvatars;
            var presentation = string.IsNullOrWhiteSpace(repository.Description) && repository.AvatarUrl is null && groupAvatars is null
                ? null : new ProjectPresentation(repository.Description, repository.AvatarUrl, avatar) { GroupAvatars = groupAvatars, };
            if (presentation != previousPresentation)
            {
                await PublishObservationAsync(slot, project, connection, token, current => current with { Presentation = presentation, },
                    cancellationToken, cacheAfterUpdate: true).ConfigureAwait(false);
            }

            if (presentation is { AvatarUrl: not null, } && (presentation.Avatar is null || refreshPresentation || initialMetadataRead)
                && slot.AvatarInFlight is not { IsCompleted: false, })
            {
                var avatarFlight = ReadAndPublishAvatarAsync(projectProvider, repository, token, slot, project, connection,
                    presentation, cancellationToken);
                slot.AvatarInFlight = avatarFlight;
                TrackFlight(avatarFlight);
            }

            if (project.Identity.Provider == RepositoryPlatform.GitLab && slot.GroupAvatarInFlight is not { IsCompleted: false, }
                && (groupAvatars is null || cachedRepository is null || refreshPresentation))
            {
                var groupFlight = ReadAndPublishGroupAvatarsAsync(projectProvider, repository, token, slot, project, connection,
                    refreshPresentation, cancellationToken);
                slot.GroupAvatarInFlight = groupFlight;
                TrackFlight(groupFlight);
            }

            _metadataConcurrency.Release();
            metadataAcquired = false;
            await _refreshConcurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;

            var guidanceTask = InspectProjectGuidanceAsync(
                projectProvider, root, project, repository, cachedRepository is null, token, cancellationToken);

            if (!repository.HasIssues)
            {
                (guidance, setup, localDiagnostic) = await guidanceTask.ConfigureAwait(false);
                observation = Empty(IssueSyncState.Unavailable, "Issues are disabled for this repository.");
            }
            else
            {
                var accumulated = new List<NativeIssue>();
                IReadOnlyList<ObservedIssue> observed = Array.Empty<ObservedIssue>();
                await foreach (var batch in projectProvider
                    .StreamOpenIssuesAsync(project.Identity.ApiBaseUri, repository.Id, token, cancellationToken)
                    .ConfigureAwait(false))
                {
                    if (batch.Count == 0)
                    {
                        continue;
                    }

                    accumulated.AddRange(batch.Where(issue => issue.IsOpen));
                    observed = IssueIntake.Observe(accumulated, project);
                    if (prior.FinishedAt is null)
                    {
                        await PublishObservationAsync(slot, project, connection, token, current => current with
                        {
                            Issues = new(IssueSyncState.Pending, observed, current.Issues.Choices, startedAt, null, null, null),
                        }, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }

                // Filters operate on the open Issue snapshot. Its metadata already contains the available filter values.
                var choices = new IssueChoices(
                    accumulated.SelectMany(issue => issue.Assignees)
                        .DistinctBy(account => account.Login, StringComparer.OrdinalIgnoreCase).ToArray(),
                    accumulated.SelectMany(issue => issue.Labels)
                        .DistinctBy(label => label.Name, StringComparer.OrdinalIgnoreCase).ToArray(),
                    accumulated.Select(issue => issue.Milestone).OfType<NativeMilestone>()
                        .DistinctBy(milestone => milestone.Title, StringComparer.OrdinalIgnoreCase).ToArray());
                (guidance, setup, localDiagnostic) = await guidanceTask.ConfigureAwait(false);
                observation = new(IssueSyncState.Fresh, observed, choices, startedAt, DateTimeOffset.UtcNow, null, null)
                { AccountAvatars = prior.AccountAvatars, };
            }

            completedProviderRead = true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (ProviderReadException exception)
        {
            var failure = exception;
            if (exception.AuthorityInvalid && secret?.RefreshToken is not null && !slot.RenewalRetried)
            {
                try
                {
                    var renewed = await _connections.RenewCredentialAsync(connection, secret, cancellationToken).ConfigureAwait(false);
                    if (renewed is not null && renewed.Token != secret.Token)
                    {
                        slot.RenewalRetried = true;
                        failure = new("GitHub authorization renewed. Refreshing issues.", false, true);
                    }
                }
                catch (ProviderReadException renewalFailure)
                {
                    failure = renewalFailure;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
            }

            LogSynchronizationRejected(project.Identity.RepositoryId, failure.AuthorityInvalid, failure.Transient);
            invalidAuthority = failure.AuthorityInvalid;
            verified = !invalidAuthority && (verified || (fingerprint is not null && slot.CredentialFingerprint == fingerprint));
            var retry = failure.RetryAt ?? (failure.Transient ? DateTimeOffset.UtcNow.Add(_workspaceOptions.TransientRetryDelay) : null);
            observation = failure.Transient && verified && fingerprint == slot.CredentialFingerprint && prior.FinishedAt is not null
                ? prior with { State = IssueSyncState.Stale, Diagnostic = failure.Message, RetryAt = retry, }
                : Empty(verified ? IssueSyncState.Unavailable : IssueSyncState.Disconnected, failure.Message, retry);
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
            try
            {
                if (metadataAcquired)
                {
                    _metadataConcurrency.Release();
                }

                if (acquired)
                {
                    _refreshConcurrency.Release();
                }
            }
            catch (ObjectDisposedException)
            {
                // Service disposed while background refresh was unwinding.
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

            var authority = await _connections.TryClaimCurrentAsync(connection, CancellationToken.None).ConfigureAwait(false);
            if (authority is null)
            {
                await ReloadCatalogAsync(CancellationToken.None, tolerateUnavailable: true).ConfigureAwait(false);
                return;
            }

            await using var authorityLifetime = authority.ConfigureAwait(false);
            var currentCredential = token is null ? null
                : await _connections.ReadCredentialAsync(connection, CancellationToken.None).ConfigureAwait(false);
            if (token is not null && token != currentCredential?.Token)
            {
                if (secret?.RefreshToken is not null && currentCredential?.RefreshToken is not null)
                {
                    SetConnected(connection.Id, currentCredential.SessionOnly);
                    slot.Due = DateTimeOffset.MinValue;
                    return;
                }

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
                InvalidateConnection(connection.Id, observation.Diagnostic);
                return;
            }

            if (InvalidCredentialDiagnostic(connection) is { } invalidDiagnostic)
            {
                InvalidateConnection(connection.Id, invalidDiagnostic);
                return;
            }

            if (verified)
            {
                SetConnected(connection.Id, sessionOnly);
                slot.CredentialFingerprint = fingerprint;
                slot.CredentialId = connection.CredentialId;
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

            var currentObservation = Reevaluate(observation);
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

            var effectiveSetup = setup ?? slot.Observation.Setup;
            slot.Observation = new(registration, guidance, currentObservation, localDiagnostic)
            { Presentation = slot.Observation.Presentation, Setup = effectiveSetup, };
            if (completedProviderRead)
            {
                slot.RenewalRetried = false;
            }

            if (observation.State == IssueSyncState.Fresh)
            {
                LogSynchronizationCompleted(project.Identity.RepositoryId);
            }

            slot.Due = DateTimeOffset.UtcNow.AddSeconds(EffectiveInterval(registration));
            if (observation.RetryAt > slot.Due)
            {
                slot.Due = observation.RetryAt.Value;
            }

            Publish();
            ScheduleCacheWrite(slot);
            if (currentObservation.State == IssueSyncState.Fresh && token is not null && _workspaceCancellation is { } workspaceLifetime)
            {
                var avatars = LoadIssueAccountAvatarsAsync(slot, registration, connection, token, currentObservation,
                    _issueAvatarReads, workspaceLifetime.Token);
                slot.IssueAvatarInFlight = avatars;
                TrackFlight(avatars);
            }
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

    private async Task<(GuidanceObservation? Guidance, ProjectSetupObservation? Setup, string? LocalDiagnostic)>
        InspectProjectGuidanceAsync(
        IProjectProvider projectProvider, string root, ProjectRegistration project, NativeRepository repository,
        bool repositoryReadThisRefresh, string token, CancellationToken cancellationToken)
    {
        string? checkout = null;
        try
        {
            checkout = WorkspacePaths.Resolve(root, project.CheckoutPath);
            var inspected = await git.InspectAsync(root, checkout, cancellationToken).ConfigureAwait(false);
            var remote = inspected.Remotes.FirstOrDefault(item => item.Name == project.RemoteName
                && ProviderEndpoints.MatchesRemoteHost(item, project.Identity.Provider, project.Identity.ApiBaseUri));
            if (remote is null)
            {
                throw new InvalidOperationException("The selected Git remote no longer identifies this repository.");
            }

            var projectPath = ProviderEndpoints.ResolveRemoteProjectPath(
                remote, project.Identity.Provider, project.Identity.ApiBaseUri);
            var nameComparison = project.Identity.Provider == RepositoryPlatform.GitHub
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!repositoryReadThisRefresh || !string.Equals(projectPath, repository.FullName, nameComparison))
            {
                // A renamed remote or older metadata still requires an authoritative path lookup.
                var matched = await projectProvider.FindRepositoryAsync(project.Identity.ApiBaseUri, projectPath, token, cancellationToken)
                    .ConfigureAwait(false);
                if (matched.Id != repository.Id)
                {
                    throw new InvalidOperationException("The selected Git remote no longer identifies this repository.");
                }
            }

            var branch = repository.DefaultBranch;
            var revision = await projectProvider
                .GetTargetRevisionAsync(project.Identity.ApiBaseUri, repository.Id, branch, token, cancellationToken)
                .ConfigureAwait(false);
            var guidance = await git.InspectGuidanceAsync(checkout, branch, revision, cancellationToken).ConfigureAwait(false);
            if (!guidance.RevisionAvailable)
            {
                var fetchUri = ProviderEndpoints.RepositoryFetchUri(project.Identity, repository.FullName);
                if (await git.FetchRevisionAsync(checkout, fetchUri, revision, project.Identity.Provider, token, cancellationToken)
                    .ConfigureAwait(false))
                {
                    guidance = await git.InspectGuidanceAsync(checkout, branch, revision, cancellationToken).ConfigureAwait(false);
                }

                if (!guidance.RevisionAvailable)
                {
                    var unavailableSetup = setupStore is null
                        ? null
                        : await git.InspectProjectSetupAsync(checkout, branch, revision,
                            await setupStore.ReadAsync(checkout, cancellationToken).ConfigureAwait(false), cancellationToken,
                            branch, project.RemoteName)
                            .ConfigureAwait(false);
                    return (guidance, unavailableSetup,
                        "The remote target revision could not be fetched into the checkout. Check repository access and refresh.");
                }
            }

            var savedSetup = setupStore is null
                ? null
                : await setupStore.ReadAsync(checkout, cancellationToken).ConfigureAwait(false);
            var setup = await git.InspectProjectSetupAsync(checkout, branch, revision, savedSetup, cancellationToken,
                branch, project.RemoteName)
                .ConfigureAwait(false);
            return (guidance, setup, null);
        }
        catch (ProviderReadException exception) when (!exception.AuthorityInvalid && !exception.Transient)
        {
            LogGuidanceFailed(project.Identity.RepositoryId, exception.GetType().Name);
            var unavailableSetup = await InspectUnavailableSetupAsync(checkout, repository.DefaultBranch, project.RemoteName,
                cancellationToken).ConfigureAwait(false);
            return (null, unavailableSetup, exception.Message);
        }
        catch (Exception exception) when (exception is not ProviderReadException
            && exception is (IOException or InvalidOperationException or ArgumentException or InvalidDataException))
        {
            LogGuidanceFailed(project.Identity.RepositoryId, exception.GetType().Name);
            var unavailableSetup = await InspectUnavailableSetupAsync(checkout, repository.DefaultBranch, project.RemoteName,
                cancellationToken).ConfigureAwait(false);
            return (null, unavailableSetup, "Checkout or target revision needs verification. Check the registered checkout and branch.");
        }
    }

    private async Task<ProjectSetupObservation?> InspectUnavailableSetupAsync(string? checkout, string branch, string remoteName,
        CancellationToken cancellationToken)
    {
        if (setupStore is null || string.IsNullOrWhiteSpace(checkout))
        {
            return null;
        }

        ProjectSetupConfiguration? savedSetup = null;
        try
        {
            savedSetup = await setupStore.ReadAsync(checkout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            savedSetup = null;
        }

        try
        {
            return await git.InspectProjectSetupAsync(checkout, branch, "", savedSetup, cancellationToken, branch, remoteName)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException
            or InvalidDataException)
        {
            return null;
        }
    }

    private async Task ReadAndPublishAvatarAsync(IProjectProvider provider, NativeRepository repository, string token,
        RefreshSlot slot, ProjectRegistration project, CatalogConnection connection, ProjectPresentation presentation,
        CancellationToken cancellationToken)
    {
        var acquired = false;
        try
        {
            await _avatarConcurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            var avatar = await provider.ReadAvatarAsync(project.Identity.ApiBaseUri, repository, token, cancellationToken)
                .ConfigureAwait(false);
            if (avatar is null)
            {
                return;
            }

            await PublishObservationAsync(slot, project, connection, token,
                current => current.Presentation is { } latest && latest.AvatarUrl == presentation.AvatarUrl
                    && (latest.Avatar is not { } previousAvatar || !previousAvatar.Span.SequenceEqual(avatar))
                    ? current with { Presentation = latest with { Avatar = avatar, }, } : current,
                cancellationToken, cacheAfterUpdate: true).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The Web image request is independent of Issue synchronization and ends with the Project lifetime.
        }
        finally
        {
            if (acquired)
            {
                try
                {
                    _avatarConcurrency.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Service disposed while the avatar request was unwinding.
                }
            }
        }
    }

    private static IEnumerable<NativeAccount> IssueAccounts(IssueObservation observation)
    {
        return observation.Issues.SelectMany(item => item.Issue.Assignees.Append(item.Issue.Author).OfType<NativeAccount>())
            .Where(account => account.AvatarUrl is not null).DistinctBy(account => account.AvatarUrl!.OriginalString);
    }

    private async Task ReadAndPublishGroupAvatarsAsync(IProjectProvider provider, NativeRepository repository, string token,
        RefreshSlot slot, ProjectRegistration project, CatalogConnection connection, bool refresh, CancellationToken cancellationToken)
    {
        var images = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var group = repository.FullName;
        try
        {
            while (group.LastIndexOf('/', StringComparison.Ordinal) is var separator && separator > 0)
            {
                group = group[..separator];
                var path = group;
                var now = DateTimeOffset.UtcNow;
                var next = new GroupAvatarRead(now, new(() => ReadGroupAvatarAsync(provider, project.Identity.ApiBaseUri, path,
                    token, cancellationToken)));
                var read = _groupAvatarReads.AddOrUpdate((connection.CredentialId, path), next, (_, previous) =>
                    now - previous.StartedAt >= _workspaceOptions.GroupAvatarCacheDuration
                    || (refresh && previous.Read.IsValueCreated && previous.Read.Value.IsCompleted) ? next : previous);
                var image = await read.Read.Value.ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (image is not null)
                {
                    images[path] = image;
                }
            }

            await PublishObservationAsync(slot, project, connection, token, current => current with
            {
                Presentation = (current.Presentation ?? new(null, null, null)) with { GroupAvatars = images, },
            }, cancellationToken, cacheAfterUpdate: true).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Group images have the same lifetime as the project observation.
        }
    }

    private async Task<string?> ReadGroupAvatarAsync(IProjectProvider provider, Uri apiBaseUri, string path, string token,
        CancellationToken cancellationToken)
    {
        var acquired = false;
        try
        {
            await _avatarConcurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(_workspaceOptions.GroupAvatarRequestTimeout);
            var image = await provider.ReadGroupAvatarAsync(apiBaseUri, path, token, deadline.Token).ConfigureAwait(false);
            return image is { Length: > 0, } ? Convert.ToBase64String(image) : null;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or HttpRequestException
            or ArgumentException or OperationCanceledException)
        {
            return null;
        }
        finally
        {
            if (acquired)
            {
                try
                {
                    _avatarConcurrency.Release();
                }
                catch (ObjectDisposedException)
                {
                    // The workspace may close while an image request is unwinding.
                }
            }
        }
    }

    private sealed record GroupAvatarRead(DateTimeOffset StartedAt, Lazy<Task<string?>> Read);

    private async Task LoadIssueAccountAvatarsAsync(RefreshSlot slot, ProjectRegistration project, CatalogConnection connection,
        string token, IssueObservation observation, ConcurrentDictionary<(Guid CredentialId, string Url), Lazy<Task<string?>>> reads,
        CancellationToken workspaceToken)
    {
        try
        {
            var accounts = IssueAccounts(observation).ToArray();
            if (accounts.Length == 0 && observation.AccountAvatars is null)
            {
                return;
            }

            var downloaded = await Task.WhenAll(accounts.Select(async account =>
            {
                var url = account.AvatarUrl!.OriginalString;
                var key = (connection.CredentialId, url);
                if (observation.AccountAvatars?.TryGetValue(url, out var cached) == true)
                {
                    reads.TryAdd(key, new(() => Task.FromResult<string?>(cached)));
                    return (Url: url, Data: (string?)cached);
                }

                var read = reads.GetOrAdd(key, _ => new(() => ReadIssueAccountAvatarAsync(connection, account, token, workspaceToken)));
                var flight = read.Value;
                TrackFlight(flight);
                var data = await flight.WaitAsync(slot.Token).ConfigureAwait(false);
                if (data is null)
                {
                    reads.TryRemove(new KeyValuePair<(Guid CredentialId, string Url), Lazy<Task<string?>>>(key, read));
                }

                return (Url: url, Data: data);
            })).ConfigureAwait(false);
            await PublishObservationAsync(slot, project, connection, token, current =>
            {
                var urls = IssueAccounts(current.Issues).Select(account => account.AvatarUrl!.OriginalString).ToHashSet();
                var previous = current.Issues.AccountAvatars;
                var avatars = previous?.Where(pair => urls.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value)
                    ?? [];
                foreach (var item in downloaded)
                {
                    if (item.Data is not null && urls.Contains(item.Url))
                    {
                        avatars[item.Url] = item.Data;
                    }
                }

                if (avatars.Count == (previous?.Count ?? 0)
                    && avatars.All(pair => previous?.TryGetValue(pair.Key, out var old) == true && old == pair.Value))
                {
                    return current;
                }

                return current with { Issues = current.Issues with { AccountAvatars = avatars, }, };
            }, slot.Token, cacheAfterUpdate: true).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException)
        {
            // Avatar hydration follows the project and workspace lifetime.
        }
    }

    private async Task<string?> ReadIssueAccountAvatarAsync(CatalogConnection connection, NativeAccount account, string token,
        CancellationToken cancellationToken)
    {
        var acquired = false;
        try
        {
            await _avatarConcurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            var image = await Provider(connection.Provider).ReadAccountAvatarAsync(connection.ApiBaseUri, account, token,
                cancellationToken).ConfigureAwait(false);
            return image is { Length: > 0, } ? Convert.ToBase64String(image) : null;
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or InvalidOperationException
            or HttpRequestException or ArgumentException)
        {
            return null;
        }
        finally
        {
            if (acquired)
            {
                try
                {
                    _avatarConcurrency.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Service disposed while the avatar request was unwinding.
                }
            }
        }
    }

    private async Task PublishObservationAsync(RefreshSlot slot, ProjectRegistration project, CatalogConnection connection,
        string token,
        Func<ProjectObservation, ProjectObservation> update, CancellationToken cancellationToken, bool cacheAfterUpdate = false)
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

            var authority = await WaitForCurrentConnectionAsync(connection, cancellationToken).ConfigureAwait(false);
            if (authority is null)
            {
                await ReloadCatalogAsync(cancellationToken, tolerateUnavailable: true).ConfigureAwait(false);
                return;
            }

            await using var authorityLifetime = authority.ConfigureAwait(false);
            if ((await credentials.ReadAsync(connection.CredentialId, cancellationToken).ConfigureAwait(false))?.Token != token)
            {
                return;
            }

            var updated = update(slot.Observation);
            if (updated == slot.Observation)
            {
                return;
            }

            slot.Observation = updated;
            Publish();
            if (cacheAfterUpdate)
            {
                ScheduleCacheWrite(slot, connection.CredentialId);
            }
        }
        finally
        {
            ReleaseGate();
        }
    }

    private async Task<bool> CheckCredentialGenerationAsync(RefreshSlot slot, CatalogConnection connection, string fingerprint,
        bool renewable, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var identity = slot.Observation.Registration.Identity;
            if (!_slots.TryGetValue(identity, out var current) || !ReferenceEquals(current, slot)
                || !await _connections.IsCurrentAsync(connection, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            if (renewable)
            {
                // OAuth rotation retains the verified account and credential ID, so ongoing Task authority stays valid.
                return true;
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
                    other.CredentialId = null;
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

    private async Task<ProjectRegistration> PrepareSelectedProjectAsync(WorkspaceRemoteSelection selection, CatalogConnection connection,
        string token, CancellationToken cancellationToken)
    {
        var path = WorkspacePaths.Resolve(_root!, selection.RelativePath);
        var checkout = await git.InspectAsync(_root!, path, cancellationToken).ConfigureAwait(false);
        var remote = checkout.Remotes.FirstOrDefault(item
            => item.Name == selection.RemoteName && item.FullName == selection.FullName
            && ProviderEndpoints.MatchesRemoteHost(item, connection.Provider, connection.ApiBaseUri))
            ?? throw new InvalidOperationException("The selected Git remote changed. Refresh and select it again.");
        var projectPath = ProviderEndpoints.ResolveRemoteProjectPath(remote, connection.Provider, connection.ApiBaseUri);
        var repository = await Provider(connection.Provider)
            .FindRepositoryAsync(connection.ApiBaseUri, projectPath, token, cancellationToken)
            .ConfigureAwait(false);
        var identity = new RepositoryIdentity(connection.Provider, connection.ApiBaseUri, repository.Id);
        if (RequireManifest().Projects.Any(project => project.Identity == identity || project.CheckoutPath == checkout.RelativePath))
        {
            throw new InvalidOperationException("Repository or checkout already registered. Relink explicitly if needed.");
        }

        UpdateDiscovered(checkout);
        return CreateRegistration(identity, connection, repository, checkout.RelativePath, remote.Name);
    }

    private static ProjectRegistration CreateRegistration(RepositoryIdentity identity, CatalogConnection connection,
        NativeRepository repository, string checkoutPath, string remoteName)
    {
        return new(identity, connection.Id, repository.OwnerId, repository.FullName, repository.DefaultBranch, checkoutPath, remoteName,
            null, IssueIntakeRule.Default, ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS, connection.AccountId);
    }

    private void UpdateDiscovered(GitCheckout updated)
    {
        _discovered = _discovered.Select(item => item.RelativePath == updated.RelativePath ? updated : item).ToArray();
        Publish();
    }

    private async Task<string> GetVerifiedTokenAsync(CatalogConnection connection, CancellationToken cancellationToken,
        IConnectionCatalogClaim? catalogClaim = null)
    {
        try
        {
            var secret = await GetVerifiedCredentialAsync(connection, cancellationToken, catalogClaim).ConfigureAwait(false);
            SetConnected(connection.Id, secret.SessionOnly);
            return secret.Token;
        }
        catch (ProviderReadException exception) when (exception.AuthorityInvalid)
        {
            if (await _connections.IsCurrentAsync(connection, cancellationToken).ConfigureAwait(false))
            {
                InvalidateConnection(connection.Id, exception.Message);
            }
            else
            {
                await ReloadCatalogAsync(cancellationToken, tolerateUnavailable: true).ConfigureAwait(false);
            }

            throw;
        }
    }

    private void InvalidateConnection(Guid connectionId, string? diagnostic)
    {
        _connected.Remove(connectionId);
        if (_catalog.Connections.FirstOrDefault(item => item.Id == connectionId) is { } connection)
        {
            var reconnect = $"Reconnect the {ProviderDisplayName(connection.Provider)} account.";
            _invalidCredentials.TryAdd((connection.Id, connection.CredentialId),
                string.IsNullOrWhiteSpace(diagnostic) ? reconnect : $"{diagnostic} {reconnect}");
        }

        var linked = _slots.Values.Where(item => item.Observation.Registration.ConnectionId == connectionId)
            .Select(item => item.Observation.Registration).ToArray();
        foreach (var project in linked)
        {
            ReplaceSlot(project);
            Disconnect(_slots[project.Identity]);
        }

        Publish();
        if (_document is not { } document)
        {
            return;
        }

        _ = ScheduleAttachmentAsync(document.Manifest);
    }

    private static IssueObservation Reevaluate(IssueObservation issues)
    {
        return issues with
        {
            Issues = issues.Issues.Select(item => item with
            {
                IsCandidate = issues.State == IssueSyncState.Fresh && item.Issue.IsOpen,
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

        _slots.Add(project.Identity, new(project, _workspaceCancellation?.Token ?? CancellationToken.None));
    }

    private void SeedPresentation(RefreshSlot slot, CatalogConnection connection, NativeRepository repository, string token)
    {
        slot.Repository = repository;
        slot.MetadataAt = DateTimeOffset.UtcNow;
        slot.MetadataFingerprint = Fingerprint(token);
        if (string.IsNullOrWhiteSpace(repository.Description) && repository.AvatarUrl is null)
        {
            return;
        }

        var presentation = new ProjectPresentation(repository.Description, repository.AvatarUrl, null);
        slot.Observation = slot.Observation with { Presentation = presentation, };
        ScheduleCacheWrite(slot, connection.CredentialId);
        if (presentation.AvatarUrl is null)
        {
            return;
        }

        slot.AvatarInFlight = ReadAndPublishAvatarAsync(Provider(connection.Provider), repository, token, slot,
            slot.Observation.Registration, connection, presentation, slot.Token);
        TrackFlight(slot.AvatarInFlight);
    }

    private void Reset()
    {
        _workspaceCancellation?.Cancel();
        _workspaceCancellation?.Dispose();
        _workspaceCancellation = null;
        _issueAvatarReads = [];
        _groupAvatarReads = [];
        _accountVerificationReads = [];
        _attachmentFlight = null;
        _attachmentRequested = false;
        _nextAttachmentAttempt = DateTimeOffset.MinValue;
        foreach (var slot in _slots.Values)
        {
            slot.Dispose();
        }

        _slots.Clear();
        _discovered = [];
        _isDiscovering = false;
        _root = null;
        _document = null;
    }

    private bool HasPendingConnections(WorkspaceManifest manifest, CatalogConnection? specificConnection)
    {
        var linked = manifest.Projects.Select(project => project.CheckoutPath).ToHashSet(StringComparer.Ordinal);
        var connections = specificConnection is null ? _catalog.Connections : [specificConnection,];
        return connections.Any(connection => manifest.Projects.Any(project => NeedsConnection(project, connection))
            || _discovered.Any(item => !linked.Contains(item.RelativePath) && MatchesCheckout(item, connection)));
    }

    private bool NeedsConnection(ProjectRegistration project, CatalogConnection connection)
    {
        return _connected.Contains(connection.Id) && connection.Provider == project.Identity.Provider
            && connection.ApiBaseUri == project.Identity.ApiBaseUri
            && (connection.Id != project.ConnectionId || connection.AccountId == project.ConnectionAccountId)
            && (BoundConnection(project) is null || !_connected.Contains(project.ConnectionId));
    }

    private Task ScheduleAttachmentAsync(WorkspaceManifest manifest, CatalogConnection? connection = null)
    {
        _nextAttachmentAttempt = DateTimeOffset.UtcNow.Add(_workspaceOptions.AttachmentRetryInterval);
        if (_workspaceCancellation is not { } cancellation)
        {
            return Task.CompletedTask;
        }

        var pending = HasPendingConnections(manifest, connection);
        if (_attachmentFlight is { IsCompleted: false, } active)
        {
            _attachmentRequested |= pending;
            return active;
        }

        if (!pending)
        {
            return Task.CompletedTask;
        }

        _attachmentFlight = AttachInBackgroundAsync(cancellation.Token);
        TrackFlight(_attachmentFlight);
        Publish();
        return _attachmentFlight;
    }

    private bool MatchesCheckout(GitCheckout checkout, CatalogConnection connection)
    {
        var origin = checkout.Remotes.FirstOrDefault(remote => remote.Name == "origin");
        return _connected.Contains(connection.Id) && (origin is null
            ? checkout.Remotes.Any(remote => ProviderEndpoints.MatchesRemoteHost(remote, connection.Provider, connection.ApiBaseUri))
            : ProviderEndpoints.MatchesRemoteHost(origin, connection.Provider, connection.ApiBaseUri));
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

    private async Task AttachConnectionInBackgroundAsync(CatalogConnection connection, HashSet<Guid> renewalAttempts,
        CancellationToken cancellationToken)
    {
        try
        {
            string root;
            GitCheckout[] matchingCheckouts;
            ProjectRegistration[] disconnectedProjects;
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
                    .Where(item => !linked.Contains(item.RelativePath) && MatchesCheckout(item, connection))
                    .ToArray();
                disconnectedProjects = _document.Manifest.Projects.Where(project => NeedsConnection(project, connection)).ToArray();
            }
            finally
            {
                _gate.Release();
            }

            if (matchingCheckouts.Length == 0 && disconnectedProjects.Length == 0)
            {
                return;
            }

            string token;
            try
            {
                token = (await GetVerifiedCredentialAsync(connection, cancellationToken).ConfigureAwait(false)).Token;
            }
            catch (ProviderReadException exception)
            {
                await MarkCheckoutsDiagnosticAsync(root, matchingCheckouts, exception.Message, exception.AuthorityInvalid,
                    connection, cancellationToken).ConfigureAwait(false);
                return;
            }

            var projectProvider = Provider(connection.Provider);
            if (!await RecoverProjectConnectionsAsync(root, disconnectedProjects, connection, projectProvider, token,
                    renewalAttempts, cancellationToken)
                .ConfigureAwait(false))
            {
                return;
            }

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
                        await ReloadCatalogAsync(cancellationToken).ConfigureAwait(false);
                        var authority = await WaitForCurrentConnectionAsync(connection, cancellationToken).ConfigureAwait(false);
                        if (authority is null)
                        {
                            return;
                        }

                        await using var authorityLifetime = authority.ConfigureAwait(false);
                        if ((await credentials.ReadAsync(connection.CredentialId, cancellationToken).ConfigureAwait(false))?.Token != token)
                        {
                            _attachmentRequested = true;
                            return;
                        }

                        if (!ConnectionService.Matches(authority.Catalog, connection) || !MatchesCheckout(inspected, connection))
                        {
                            return;
                        }

                        if (manifest.Projects.Any(project => project.CheckoutPath == inspected.RelativePath))
                        {
                            continue;
                        }

                        if (manifest.Projects.Any(project => project.Identity == identity))
                        {
                            UpdateDiscovered(inspected with { Diagnostic = "Repository already registered. Relink if needed.", });
                            continue;
                        }

                        var project = CreateRegistration(identity, connection, repository, inspected.RelativePath, remote.Name);
                        await SaveAsync(manifest with { Projects = [.. manifest.Projects, project,], }, cancellationToken)
                            .ConfigureAwait(false);
                        ReplaceSlot(project);
                        var slot = _slots[identity];
                        slot.DeferContent = true;
                        SeedPresentation(slot, connection, repository, token);
                        Publish();
                    }
                    finally
                    {
                        ReleaseGate();
                    }
                }
                catch (ProviderReadException exception)
                {
                    await MarkCheckoutsDiagnosticAsync(root, [checkout,], exception.Message, exception.AuthorityInvalid,
                        connection, cancellationToken, token, renewalAttempts).ConfigureAwait(false);
                    if (exception.AuthorityInvalid || exception.Transient)
                    {
                        return;
                    }
                }
                catch (InvalidOperationException exception)
                {
                    await MarkCheckoutsDiagnosticAsync(root, [checkout,], exception.Message, false, connection, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException
                    or UnauthorizedAccessException)
                {
                    await MarkCheckoutsDiagnosticAsync(root, [checkout,],
                        "The checkout changed or is unavailable. Refresh Git projects.", false, connection, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Workspace closed or reopened before background attachment finished.
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException
            or InvalidDataException or HttpRequestException)
        {
            LogConnectionFailed(exception.GetType().Name);
        }
    }

    private async Task<bool> RecoverProjectConnectionsAsync(string root, ProjectRegistration[] projects, CatalogConnection connection,
        IProjectProvider provider, string token, HashSet<Guid> renewalAttempts, CancellationToken cancellationToken)
    {
        var verified = new List<(ProjectRegistration Project, NativeRepository Repository)>();
        foreach (var project in projects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var repository = await provider.GetRepositoryAsync(project.Identity.ApiBaseUri, project.Identity.RepositoryId, token,
                    cancellationToken).ConfigureAwait(false);
                if (repository.Id == project.Identity.RepositoryId)
                {
                    verified.Add((project, repository));
                }
            }
            catch (ProviderReadException exception)
            {
                LogSynchronizationRejected(project.Identity.RepositoryId, exception.AuthorityInvalid, exception.Transient);
                if (exception.AuthorityInvalid)
                {
                    await MarkCheckoutsDiagnosticAsync(root, [], exception.Message, true, connection, cancellationToken,
                        token, renewalAttempts)
                        .ConfigureAwait(false);
                    return false;
                }

                if (exception.Transient)
                {
                    break;
                }
            }
        }

        if (verified.Count == 0)
        {
            return true;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_root != root || _document is null || cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            var authority = await WaitForCurrentConnectionAsync(connection, cancellationToken).ConfigureAwait(false);
            if (authority is null)
            {
                return false;
            }

            await using var lifetime = authority.ConfigureAwait(false);
            if ((await credentials.ReadAsync(connection.CredentialId, cancellationToken).ConfigureAwait(false))?.Token != token)
            {
                _attachmentRequested = true;
                return false;
            }

            var manifest = RequireManifest();
            var replacements = verified.Where(item => manifest.Projects.Any(current => current == item.Project
                && NeedsConnection(current, connection))).ToDictionary(item => item.Project.Identity, item => item);
            if (replacements.Count == 0)
            {
                return true;
            }

            var registrations = manifest.Projects.Select(project => replacements.TryGetValue(project.Identity, out var item)
                ? project with
                {
                    ConnectionId = connection.Id,
                    ConnectionAccountId = connection.AccountId,
                    LastKnownOwnerId = item.Repository.OwnerId,
                    LastKnownFullName = item.Repository.FullName,
                    LastKnownDefaultBranch = item.Repository.DefaultBranch,
                } : project).ToArray();
            await SaveAsync(manifest with { Projects = registrations, }, cancellationToken).ConfigureAwait(false);
            foreach (var project in registrations.Where(project => replacements.ContainsKey(project.Identity)))
            {
                ReplaceSlot(project);
                var slot = _slots[project.Identity];
                slot.DeferContent = true;
                SeedPresentation(slot, connection, replacements[project.Identity].Repository, token);
            }

            Publish();
            return true;
        }
        finally
        {
            ReleaseGate();
        }
    }

    private async Task<HostCredential> GetVerifiedCredentialAsync(CatalogConnection connection, CancellationToken cancellationToken,
        IConnectionCatalogClaim? catalogClaim = null)
    {
        var providerName = ProviderDisplayName(connection.Provider);
        var secret = await _connections.ReadUsableCredentialAsync(connection, cancellationToken, catalogClaim).ConfigureAwait(false);
        var token = secret?.Token;
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ProviderReadException($"No credential is available. Reconnect the {providerName} account.", true, false);
        }

        var provider = Provider(connection.Provider);
        NativeAccount account;
        try
        {
            account = await provider.VerifyAccountAsync(connection.ApiBaseUri, token, cancellationToken).ConfigureAwait(false);
        }
        catch (ProviderReadException exception) when (exception.AuthorityInvalid && secret?.RefreshToken is not null)
        {
            var renewed = await _connections.RenewCredentialAsync(connection, secret!, cancellationToken, catalogClaim)
                .ConfigureAwait(false);
            if (renewed is null || renewed.Token == secret!.Token)
            {
                throw;
            }

            secret = renewed;
            account = await provider.VerifyAccountAsync(connection.ApiBaseUri, secret.Token, cancellationToken).ConfigureAwait(false);
        }

        if (account.Id != connection.AccountId)
        {
            throw new ProviderReadException($"The credential belongs to a different {providerName} account. Reconnect.", true, false);
        }

        return secret!;
    }

    private async Task MarkCheckoutsDiagnosticAsync(string root, IReadOnlyList<GitCheckout> checkouts, string diagnostic,
        bool invalidAuthority, CatalogConnection connection, CancellationToken cancellationToken, string? rejectedToken = null,
        HashSet<Guid>? renewalAttempts = null)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_root != root)
            {
                return;
            }

            var authority = await WaitForCurrentConnectionAsync(connection, cancellationToken).ConfigureAwait(false);
            if (authority is null)
            {
                await ReloadCatalogAsync(cancellationToken, tolerateUnavailable: true).ConfigureAwait(false);
                return;
            }

            await using var authorityLifetime = authority.ConfigureAwait(false);
            if (invalidAuthority && rejectedToken is not null)
            {
                var latest = await credentials.ReadAsync(connection.CredentialId, cancellationToken).ConfigureAwait(false);
                if (latest is not null && latest.Token != rejectedToken)
                {
                    _attachmentRequested = true;
                    return;
                }

                if (latest?.RefreshToken is not null && renewalAttempts?.Add(connection.Id) == true)
                {
                    try
                    {
                        var renewed = await _connections.RenewCredentialAsync(connection, latest, cancellationToken, authority)
                            .ConfigureAwait(false);
                        if (renewed is not null && renewed.Token != rejectedToken)
                        {
                            _attachmentRequested = true;
                            return;
                        }
                    }
                    catch (ProviderReadException exception) when (!exception.AuthorityInvalid)
                    {
                        return;
                    }
                }
            }

            foreach (var checkout in checkouts)
            {
                UpdateDiscovered(checkout with { Diagnostic = diagnostic, });
            }

            if (invalidAuthority)
            {
                InvalidateConnection(connection.Id, diagnostic);
            }
        }
        finally
        {
            ReleaseGate();
        }
    }

    private async Task AttachInBackgroundAsync(CancellationToken cancellationToken)
    {
        var renewalAttempts = new HashSet<Guid>();
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                CatalogConnection[] connections;
                await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    _attachmentRequested = false;
                    connections = _catalog.Connections.Where(connection => _connected.Contains(connection.Id)).ToArray();
                }
                finally
                {
                    ReleaseGate();
                }

                foreach (var connection in connections)
                {
                    await AttachConnectionInBackgroundAsync(connection, renewalAttempts, cancellationToken).ConfigureAwait(false);
                }

                await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    if (_attachmentRequested)
                    {
                        continue;
                    }

                    foreach (var slot in _slots.Values)
                    {
                        slot.DeferContent = false;
                    }

                    _attachmentFlight = null;
                    Publish();
                    break;
                }
                finally
                {
                    ReleaseGate();
                }
            }

            if (State.Root is { } root)
            {
                await ApplyInheritedConnectionsAsync(root, false, cancellationToken).ConfigureAwait(false);
            }

            await ScheduleDueAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (cancellationToken.IsCancellationRequested
            && exception is OperationCanceledException or ObjectDisposedException)
        {
            // Workspace closed or reopened before background attachment finished.
        }
    }

    private async Task<CachedProjectObservation?> ReadCacheSafeAsync(string root, ProjectRegistration project, Guid credentialId,
        CancellationToken cancellationToken, bool startupPreview = false)
    {
        if (cache is null)
        {
            return null;
        }

        try
        {
            var checkout = WorkspacePaths.Resolve(root, project.CheckoutPath);
            return startupPreview
                ? await cache.ReadStartupPreviewAsync(checkout, project, credentialId, cancellationToken).ConfigureAwait(false)
                : await cache.ReadAsync(checkout, project, credentialId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
            or InvalidDataException or InvalidOperationException)
        {
            return null;
        }
    }

    private void ScheduleCacheWrite(RefreshSlot slot, Guid? presentationCredentialId = null)
    {
        var observation = slot.Observation;
        var project = observation.Registration;
        if (cache is null || _root is null || _workspaceCancellation is not { IsCancellationRequested: false, }
            || (slot.CredentialId ?? presentationCredentialId) is not { } credentialId
            || BoundConnection(project)?.CredentialId != credentialId)
        {
            return;
        }

        var issues = slot.CredentialId == credentialId ? observation.Issues : Empty(IssueSyncState.Pending);
        var snapshot = new CachedProjectObservation(project.Identity, observation.Guidance, issues, observation.Diagnostic,
            credentialId)
        { Presentation = observation.Presentation, Setup = observation.Setup, };
        TrackFlight(WriteCacheSafeAsync(WorkspacePaths.Resolve(_root, project.CheckoutPath), project, credentialId, snapshot));
    }

    private async Task WriteCacheSafeAsync(string checkout, ProjectRegistration project, Guid credentialId,
        CachedProjectObservation snapshot)
    {
        if (cache is null)
        {
            return;
        }

        try
        {
            await cache.WriteAsync(checkout, project, credentialId, snapshot, CancellationToken.None).ConfigureAwait(false);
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
        return _connections.Provider(platform);
    }

    private CatalogConnection Connection(Guid id)
    {
        return _catalog.Connections.FirstOrDefault(item => item.Id == id)
            ?? throw new InvalidOperationException("Select a registered repository connection.");
    }

    private CatalogConnection? BoundConnection(ProjectRegistration project)
    {
        return _catalog.Connections.FirstOrDefault(item => item.Id == project.ConnectionId
            && item.Provider == project.Identity.Provider && item.ApiBaseUri == project.Identity.ApiBaseUri
            && item.AccountId == project.ConnectionAccountId);
    }

    private async Task<IConnectionCatalogClaim> RequireCurrentConnectionAsync(CatalogConnection connection,
        CancellationToken cancellationToken)
    {
        return await WaitForCurrentConnectionAsync(connection, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The repository Connection changed or is busy. Select it again.");
    }

    private async Task<IConnectionCatalogClaim?> WaitForCurrentConnectionAsync(CatalogConnection connection,
        CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow.Add(_fileLockOptions.LockTimeout);
        while (true)
        {
            var claim = await _connections.TryClaimCurrentAsync(connection, cancellationToken).ConfigureAwait(false);
            if (claim is not null)
            {
                return claim;
            }

            if (DateTimeOffset.UtcNow >= deadline
                || !await _connections.IsCurrentAsync(connection, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            await Task.Delay(_fileLockOptions.ProjectStoreRetryDelay, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task ReloadCatalogAsync(CancellationToken cancellationToken, bool force = false, bool tolerateUnavailable = false)
    {
        ConnectionCatalog current;
        try
        {
            current = await _connections.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _catalog = ConnectionCatalog.Empty();
            _connected.Clear();
            _sessionOnly.Clear();
            foreach (var project in _slots.Values.Select(item => item.Observation.Registration).ToArray())
            {
                ReplaceSlot(project);
                Disconnect(_slots[project.Identity]);
            }

            Publish();
            if (tolerateUnavailable)
            {
                return;
            }

            throw;
        }

        if (!force && current.Revision == _catalog.Revision && current.Connections.SequenceEqual(_catalog.Connections)
            && !current.Connections.Any(connection => _connected.Contains(connection.Id)
                && InvalidCredentialDiagnostic(connection) is not null))
        {
            return;
        }

        var validConnections = current.Connections.Where(connection => InvalidCredentialDiagnostic(connection) is null).ToArray();
        var credentialReads = await Task.WhenAll(validConnections
            .Select(item => item.CredentialId)
            .Distinct()
            .Select(async credentialId =>
            {
                try
                {
                    return (
                        CredentialId: credentialId,
                        Secret: await credentials.ReadAsync(credentialId, cancellationToken).ConfigureAwait(false));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    return (CredentialId: credentialId, Secret: (HostCredential?)null);
                }
            })).ConfigureAwait(false);
        var secretsByCredential = credentialReads
            .Where(item => item.Secret is not null)
            .ToDictionary(item => item.CredentialId, item => item.Secret!);
        var available = new List<(Guid Id, bool SessionOnly)>(validConnections.Length);
        foreach (var connection in validConnections)
        {
            if (secretsByCredential.TryGetValue(connection.CredentialId, out var secret))
            {
                available.Add((connection.Id, secret.SessionOnly));
            }
        }

        var previous = _catalog.Connections.ToDictionary(item => item.Id, item => item.CredentialId);
        _catalog = current;
        _connected.Clear();
        _sessionOnly.Clear();
        foreach (var connection in available)
        {
            SetConnected(connection.Id, connection.SessionOnly);
        }

        foreach (var project in _slots.Values.Select(slot => slot.Observation.Registration).ToArray())
        {
            var connection = BoundConnection(project);
            if (connection is null || previous.GetValueOrDefault(project.ConnectionId) != connection.CredentialId
                || !_connected.Contains(project.ConnectionId))
            {
                ReplaceSlot(project);
                if (connection is null || !_connected.Contains(project.ConnectionId))
                {
                    Disconnect(_slots[project.Identity]);
                }
            }
        }

        Publish();
    }

    private void Disconnect(RefreshSlot slot)
    {
        var connection = BoundConnection(slot.Observation.Registration);
        var diagnostic = connection is not null ? InvalidCredentialDiagnostic(connection) : null;
        var issues = Empty(IssueSyncState.Disconnected,
            diagnostic ?? "Select or reconnect a compatible repository Connection in Application Settings.");
        slot.Observation = new(slot.Observation.Registration, null, issues, null);
        slot.Due = DateTimeOffset.UtcNow.AddSeconds(EffectiveInterval(slot.Observation.Registration));
    }

    private string? InvalidCredentialDiagnostic(CatalogConnection connection)
    {
        return _invalidCredentials.GetValueOrDefault((connection.Id, connection.CredentialId));
    }

    internal static (Guid WorkspaceId, Guid ProjectStateId, string Checkout) ProjectLocation(WorkspaceState state,
        RepositoryIdentity project)
    {
        if (state.Root is not null && state.Manifest is { } manifest
            && manifest.Projects.FirstOrDefault(item => item.Identity == project) is { } registration
            && registration.ProjectStateId != Guid.Empty)
        {
            return (manifest.WorkspaceId, registration.ProjectStateId, WorkspacePaths.Resolve(state.Root, registration.CheckoutPath));
        }

        throw new InvalidOperationException("Select a registered Project in an open Workspace.");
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
        var connections = _catalog.Connections.Select(item => new ConnectionObservation(
                new(item.Id, item.Provider, item.ApiBaseUri, item.AccountId, item.LastKnownLogin),
                _connected.Contains(item.Id), _sessionOnly.Contains(item.Id), item.DisplayName)
        { Profile = item.Profile, CredentialGeneration = item.CredentialId, }).ToArray();
        Volatile.Write(ref _state, new(_root, _document?.Manifest, connections,
            _slots.Values.Select(item => item.Observation).ToArray(), _discovered)
        {
            IsDiscovering = _isDiscovering,
            IsInitializing = _attachmentFlight is { IsCompleted: false, } || _slots.Values.Any(slot => slot.Observation.IsRefreshing),
        });
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    [Singleton<IWorkspaceService>]
    internal static IWorkspaceService AsContract(WorkspaceService service)
    {
        return service;
    }

    internal async Task<TaskWorkspaceContext> CaptureTaskContextAsync(RepositoryIdentity identity,
        IReadOnlyList<TaskIssueSelection> selection, CancellationToken cancellationToken, string? expectedTarget = null)
    {
        var contexts = await CaptureTaskContextsAsync(identity, selection, cancellationToken, expectedTarget is not null)
            .ConfigureAwait(false);
        if (contexts.Count != 1 || (expectedTarget is not null && contexts[0].Target.Branch != expectedTarget))
        {
            throw new InvalidOperationException("The selected Issues must share a verified target branch.");
        }

        return contexts[0];
    }

    internal async Task<TaskProjectReadSnapshot> CaptureTaskReadSnapshotAsync(RepositoryIdentity identity,
        IReadOnlyCollection<string> targetBranches, IReadOnlyCollection<TaskIssueSelection> sourceSelections,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(targetBranches);
        ArgumentNullException.ThrowIfNull(sourceSelections);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var manifest = RequireManifest();
            var registration = Project(identity);
            await ReloadCatalogAsync(cancellationToken).ConfigureAwait(false);
            var slot = _slots[identity];
            var cachedIssues = slot.Observation.Issues;
            var root = _root!;
            var document = _document!;
            var catalogClaim = await _connections.ClaimAsync(cancellationToken).ConfigureAwait(false);
            await using var catalogLifetime = catalogClaim.ConfigureAwait(false);
            var manifestClaim = await manifests.ClaimAsync(root, cancellationToken).ConfigureAwait(false);
            await using var manifestLifetime = manifestClaim.ConfigureAwait(false);
            await VerifyManifestAsync(root, document.Revision, cancellationToken).ConfigureAwait(false);
            var connection = BoundConnection(registration) ?? throw new InvalidOperationException("Reconnect the repository Connection.");
            if (!ConnectionService.Matches(catalogClaim.Catalog, connection))
            {
                throw new InvalidOperationException("The repository Connection changed.");
            }

            var token = await GetVerifiedTokenAsync(connection, cancellationToken, catalogClaim).ConfigureAwait(false);
            var credentialClaim = await credentials.ClaimAsync(connection.CredentialId, cancellationToken).ConfigureAwait(false);
            await using var credentialLifetime = credentialClaim.ConfigureAwait(false);
            var credential = await RequireClaimedCredentialAsync(connection, token, cancellationToken).ConfigureAwait(false);
            var repository = await VerifyRepositoryAsync(root, registration, token, cancellationToken).ConfigureAwait(false);
            var issues = await Provider(identity.Provider)
                .ListIssuesAsync(identity.ApiBaseUri, identity.RepositoryId, token, cancellationToken).ConfigureAwait(false);
            var fresh = IssueIntake.Observe(issues, registration);
            var directory = WorkspacePaths.Resolve(root, registration.CheckoutPath);
            var branches = new Dictionary<string, TaskBranchContext>(StringComparer.Ordinal);
            foreach (var branch in targetBranches.Distinct(StringComparer.Ordinal))
            {
                branches[branch] = await ReadBranchAsync(directory, identity, branch, token, cancellationToken)
                    .ConfigureAwait(false);
            }

            var discussions = new Dictionary<long, NativeIssueDiscussion>();
            var freshBySelection = fresh.ToDictionary(item => item.Reference);
            foreach (var selection in sourceSelections.Distinct())
            {
                if (!freshBySelection.TryGetValue(selection, out var observed)
                    || discussions.ContainsKey(observed.Issue.Id))
                {
                    continue;
                }

                discussions[observed.Issue.Id] = await ReadDiscussionAsync(identity, observed.Issue, token, cancellationToken)
                    .ConfigureAwait(false);
            }

            var fingerprint = AuthorityFingerprint(connection, credential);
            var manifestRevision = document.Revision;
            var workspaceId = manifest.WorkspaceId;
            var credentialId = connection.CredentialId;
            var defaultBranch = repository.DefaultBranch;
            return new(workspaceId, registration.ProjectStateId, directory, (selection, targetBranch) =>
            {
                ArgumentNullException.ThrowIfNull(selection);
                if (selection.Count == 0 || selection.Select(item => item.IssueId).Distinct().Count() != selection.Count)
                {
                    throw new InvalidOperationException("Select one or more distinct eligible Issues.");
                }

                SelectedSources(cachedIssues, selection);
                var sources = SelectSources(fresh, selection);
                if (!branches.TryGetValue(targetBranch, out var branch))
                {
                    throw new InvalidOperationException("The target branch cannot be verified.");
                }

                if (branch.Diagnostic is { } diagnostic)
                {
                    throw new InvalidOperationException(diagnostic);
                }

                var context = new TaskWorkspaceContext(workspaceId, root, registration, manifestRevision, slot,
                    fingerprint, credentialId, directory, sources, branch, defaultBranch);
                return (context, branch, discussions);
            });
        }
        finally
        {
            ReleaseGate();
        }
    }

    internal async Task<IReadOnlyList<TaskWorkspaceContext>> CaptureTaskContextsAsync(RepositoryIdentity identity,
        IReadOnlyList<TaskIssueSelection> selection, CancellationToken cancellationToken, bool groupByIssueBranch = true)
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
            await ReloadCatalogAsync(cancellationToken).ConfigureAwait(false);
            var slot = _slots[identity];
            SelectedSources(slot.Observation.Issues, selection);
            var root = _root!;
            var document = _document!;
            var catalogClaim = await _connections.ClaimAsync(cancellationToken).ConfigureAwait(false);
            await using var catalogLifetime = catalogClaim.ConfigureAwait(false);
            var manifestClaim = await manifests.ClaimAsync(root, cancellationToken).ConfigureAwait(false);
            await using var manifestLifetime = manifestClaim.ConfigureAwait(false);
            await VerifyManifestAsync(root, document.Revision, cancellationToken).ConfigureAwait(false);
            var connection = BoundConnection(registration) ?? throw new InvalidOperationException("Reconnect the repository Connection.");
            if (!ConnectionService.Matches(catalogClaim.Catalog, connection))
            {
                throw new InvalidOperationException("The repository Connection changed.");
            }

            var token = await GetVerifiedTokenAsync(connection, cancellationToken, catalogClaim).ConfigureAwait(false);
            var credentialClaim = await credentials.ClaimAsync(connection.CredentialId, cancellationToken).ConfigureAwait(false);
            await using var credentialLifetime = credentialClaim.ConfigureAwait(false);
            var credential = await RequireClaimedCredentialAsync(connection, token, cancellationToken).ConfigureAwait(false);
            var repository = await VerifyRepositoryAsync(root, registration, token, cancellationToken).ConfigureAwait(false);
            var issues = await Provider(identity.Provider)
                .ListIssuesAsync(identity.ApiBaseUri, identity.RepositoryId, token, cancellationToken).ConfigureAwait(false);
            var fresh = IssueIntake.Observe(issues, registration);
            var sources = SelectSources(fresh, selection);
            var directory = WorkspacePaths.Resolve(root, registration.CheckoutPath);
            var groups = sources.GroupBy(source => groupByIssueBranch ? IssueTargetBranch.Resolve(source.Issue, repository.DefaultBranch)
                : (repository.DefaultBranch, null));
            var contexts = new List<TaskWorkspaceContext>();
            foreach (var group in groups)
            {
                var (branch, diagnostic) = group.Key;
                var target = diagnostic is null
                    ? await ReadBranchAsync(directory, identity, branch, token, cancellationToken,
                        groupByIssueBranch ? repository.FullName : null).ConfigureAwait(false)
                    : new TaskBranchContext(branch, "", new Dictionary<string, string>(), diagnostic);
                contexts.Add(new(manifest.WorkspaceId, root, registration, document.Revision, slot,
                    AuthorityFingerprint(connection, credential), connection.CredentialId, directory, group.ToArray(), target,
                    groupByIssueBranch ? repository.DefaultBranch : null));
            }

            return contexts;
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
                throw new InvalidOperationException("The selected Project changed.");
            }

            var root = _root!;
            await ReloadCatalogAsync(cancellationToken).ConfigureAwait(false);
            var catalogClaim = await _connections.ClaimAsync(cancellationToken).ConfigureAwait(false);
            await using var catalogLifetime = catalogClaim.ConfigureAwait(false);
            var manifestClaim = await manifests.ClaimAsync(root, cancellationToken).ConfigureAwait(false);
            await using var manifestLifetime = manifestClaim.ConfigureAwait(false);
            await VerifyManifestAsync(root, _document!.Revision, cancellationToken).ConfigureAwait(false);
            var connection = BoundConnection(registration) ?? throw new InvalidOperationException("Reconnect the repository Connection.");
            if (!ConnectionService.Matches(catalogClaim.Catalog, connection))
            {
                throw new InvalidOperationException("The repository Connection changed.");
            }

            var token = await GetVerifiedTokenAsync(connection, cancellationToken, catalogClaim).ConfigureAwait(false);
            var credentialClaim = await credentials.ClaimAsync(connection.CredentialId, cancellationToken).ConfigureAwait(false);
            await using var credentialLifetime = credentialClaim.ConfigureAwait(false);
            var credential = await RequireClaimedCredentialAsync(connection, token, cancellationToken).ConfigureAwait(false);
            var repository = await VerifyRepositoryAsync(root, registration, token, cancellationToken).ConfigureAwait(false);
            var directory = WorkspacePaths.Resolve(root, registration.CheckoutPath);
            var branch = targetBranch ?? repository.DefaultBranch;
            IReadOnlyDictionary<string, string> guidance = new Dictionary<string, string>();
            string? targetRevision = null;
            ProjectSetupObservation? setup = null;
            if (includeGuidance)
            {
                var target = await ReadBranchAsync(directory, context.Project, branch, token, cancellationToken).ConfigureAwait(false);
                if (target.Diagnostic is { } diagnostic)
                {
                    throw new InvalidOperationException(diagnostic);
                }

                guidance = target.Guidance;
                targetRevision = target.Revision;
                setup = target.Setup;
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

            var binding = FormattableString.Invariant($"{connection.Id:N}|{connection.CredentialId:N}|{connection.AccountId}");
            var authority = ChatProjectData.Digest(
                $"{binding}|{AuthorityFingerprint(connection, credential)}|{directory}|{registration.RemoteName}");
            var captured = new ChatProjectContext(directory, repository.FullName, branch, guidance, issues, authority,
                targetRevision, discussion, setup);
            return await action(captured, token, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ReleaseGate();
        }
    }

    internal async Task CheckChatTextAsync(ChatContext context, string text, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var catalogClaim = await _connections.ClaimAsync(cancellationToken).ConfigureAwait(false);
            await using var catalogLifetime = catalogClaim.ConfigureAwait(false);
            await CheckChatTextWhileAuthorityHeldAsync(context, text, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ReleaseGate();
        }
    }

    /// <summary>Checks content while the Workspace gate and current Connection catalog claim are held.</summary>
    internal async Task CheckChatTextWhileAuthorityHeldAsync(ChatContext context, string text, CancellationToken cancellationToken)
    {
        var manifest = RequireManifest();
        if (manifest.Projects.FirstOrDefault(item => item.Identity == context.Project) is not { } registration
            || (manifest.WorkspaceId != context.WorkspaceId && registration.ProjectStateId != context.WorkspaceId))
        {
            throw new InvalidOperationException("The selected Workspace or Project changed.");
        }

        await CheckHostChatCredentialsAsync(text, cancellationToken).ConfigureAwait(false);
    }

    internal async Task CheckAggregateChatTextAsync(string text, CancellationToken cancellationToken)
    {
        var catalogClaim = await _connections.ClaimAsync(cancellationToken).ConfigureAwait(false);
        await using var lifetime = catalogClaim.ConfigureAwait(false);
        await CheckHostChatCredentialsAsync(text, cancellationToken).ConfigureAwait(false);
    }

    private async Task CheckHostChatCredentialsAsync(string text, CancellationToken cancellationToken)
    {
        var catalog = await _connections.ReadAsync(cancellationToken).ConfigureAwait(false);
        foreach (var connection in catalog.Connections)
        {
            var credential = await credentials.ReadAsync(connection.CredentialId, cancellationToken).ConfigureAwait(false);
            if ((!string.IsNullOrWhiteSpace(credential?.Token) && text.Contains(credential.Token, StringComparison.Ordinal))
                || (!string.IsNullOrWhiteSpace(credential?.RefreshToken)
                    && text.Contains(credential.RefreshToken, StringComparison.Ordinal)))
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

    internal Task<PlanningCheckout> OpenPlanningCheckoutAsync(TaskWorkspaceContext context, in CancellationToken cancellationToken)
    {
        return git.OpenPlanningCheckoutAsync(context.WorkingDirectory, context.Target.Revision, cancellationToken);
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
            await ReloadCatalogAsync(cancellationToken).ConfigureAwait(false);
            if (_root != context.Root || _document?.Revision != context.ManifestRevision
                || _document.Manifest.WorkspaceId != context.WorkspaceId
                || !_slots.TryGetValue(context.Registration.Identity, out var current) || !ReferenceEquals(current, context.Slot))
            {
                throw new InvalidOperationException("The selected Workspace or Project changed.");
            }

            var catalogClaim = await _connections.ClaimAsync(cancellationToken).ConfigureAwait(false);
            await using var catalogLifetime = catalogClaim.ConfigureAwait(false);
            var manifestClaim = await manifests.ClaimAsync(context.Root, cancellationToken).ConfigureAwait(false);
            await using var manifestLifetime = manifestClaim.ConfigureAwait(false);
            await VerifyManifestAsync(context.Root, context.ManifestRevision, cancellationToken).ConfigureAwait(false);
            var registration = Project(context.Registration.Identity);
            var connection = BoundConnection(registration) ?? throw new InvalidOperationException("Reconnect the repository Connection.");
            if (connection.CredentialId != context.CredentialId
                || !ConnectionService.Matches(catalogClaim.Catalog, connection))
            {
                throw new InvalidOperationException("The credential changed during Task preparation.");
            }

            var token = await GetVerifiedTokenAsync(connection, cancellationToken, catalogClaim).ConfigureAwait(false);
            var credentialClaim = await credentials.ClaimAsync(connection.CredentialId, cancellationToken).ConfigureAwait(false);
            await using var credentialLifetime = credentialClaim.ConfigureAwait(false);
            var credential = await RequireClaimedCredentialAsync(connection, token, cancellationToken).ConfigureAwait(false);
            if (AuthorityFingerprint(connection, credential) != context.CredentialFingerprint)
            {
                throw new InvalidOperationException("The credential changed during Task preparation.");
            }

            var repository = await VerifyRepositoryAsync(context.Root, registration, token, cancellationToken).ConfigureAwait(false);
            if (repository.DefaultBranch != (context.RepositoryDefaultBranch ?? context.Target.Branch))
            {
                throw new InvalidOperationException("The default target changed during preparation.");
            }

            var issues = await Provider(registration.Identity.Provider)
                .ListIssuesAsync(registration.Identity.ApiBaseUri, registration.Identity.RepositoryId, token, cancellationToken)
                .ConfigureAwait(false);
            var fresh = IssueIntake.Observe(issues, registration);
            var sources = SelectSources(fresh, context.Sources.Select(item => item.Reference).ToArray());
            if (context.RepositoryDefaultBranch is not null && sources.Any(source =>
                    IssueTargetBranch.Resolve(source.Issue, repository.DefaultBranch) != (context.Target.Branch, null)))
            {
                throw new InvalidOperationException("An Issue target branch changed during preparation.");
            }

            return await action(token, sources, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ReleaseGate();
        }
    }

    private async Task<HostCredential> RequireClaimedCredentialAsync(CatalogConnection connection, string token,
        CancellationToken cancellationToken)
    {
        var credential = await credentials.ReadAsync(connection.CredentialId, cancellationToken).ConfigureAwait(false);
        if (credential?.Token != token)
        {
            throw new InvalidOperationException("The repository credential changed.");
        }

        return credential;
    }

    private static string AuthorityFingerprint(CatalogConnection connection, HostCredential credential)
    {
        // A new interactive authorization gets a new credential ID; automatic rotation keeps that authority.
        return credential.RefreshToken is not null ? Fingerprint(connection.CredentialId.ToString("N")) : Fingerprint(credential.Token);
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
        CancellationToken cancellationToken, string? repositoryFullName = null)
    {
        try
        {
            var revision = await Provider(identity.Provider)
                .GetTargetRevisionAsync(identity.ApiBaseUri, identity.RepositoryId, branch, token, cancellationToken)
                .ConfigureAwait(false);
            var registration = Project(identity);
            var defaultBranch = registration.LastKnownDefaultBranch;
            var savedSetup = setupStore is null
                ? null
                : await setupStore.ReadAsync(directory, cancellationToken).ConfigureAwait(false);
            var setup = await git.InspectProjectSetupAsync(directory, branch, revision, savedSetup, cancellationToken,
                defaultBranch, registration.RemoteName).ConfigureAwait(false);
            if (repositoryFullName is not null && !setup.RevisionAvailable)
            {
                var fetchUri = ProviderEndpoints.RepositoryFetchUri(identity, repositoryFullName);
                if (!await git.FetchRevisionAsync(directory, fetchUri, revision, identity.Provider, token, cancellationToken)
                        .ConfigureAwait(false))
                {
                    return new(branch, revision, new Dictionary<string, string>(), "The target revision could not be fetched.");
                }

                setup = await git.InspectProjectSetupAsync(directory, branch, revision, savedSetup, cancellationToken,
                    defaultBranch, registration.RemoteName).ConfigureAwait(false);
            }

            if (!setup.RevisionAvailable)
            {
                return new(branch, "", new Dictionary<string, string>(), "The target revision is unavailable in the local checkout.");
            }

            var contextMap = ProjectContextMapBuilder.BuildPromptContext(setup, ProjectContextRole.Planner);
            var guidance = new Dictionary<string, string>(StringComparer.Ordinal) { [".devagents/context-map.md"] = contextMap, };
            return new(branch, revision, guidance, null, setup);
        }
        catch (ProviderReadException exception) when (!exception.AuthorityInvalid && !exception.Transient)
        {
            return new(branch, "", new Dictionary<string, string>(), "The target branch cannot be verified.");
        }
        catch (InvalidOperationException exception) when (exception is not ProviderReadException)
        {
            return new(branch, "", new Dictionary<string, string>(), "The target branch context could not be inspected.");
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
                source.Issue.Id == item.IssueId && source.Revision == item.Revision && source.Issue.State == "open")
            ?? throw new InvalidOperationException("A selected Issue is stale, unknown or no longer eligible. Refresh and select again."))
            .ToArray();
    }

    private static string Fingerprint(string token)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }

    private sealed record AccountVerificationKey(Guid ConnectionId, Guid CredentialId, string Fingerprint);

    private sealed record AccountVerification(NativeAccount Account, DateTimeOffset VerifiedAt);

    private sealed class DiscoveryProgress(Action<GitCheckout> report) : IProgress<GitCheckout>
    {
        private readonly object _sync = new();

        public void Report(GitCheckout value)
        {
            lock (_sync)
            {
                report(value);
            }
        }
    }

    private sealed class RefreshSlot : IDisposable
    {
        private readonly CancellationTokenSource _cancellation;

        public RefreshSlot(ProjectRegistration project, in CancellationToken workspaceCancellation)
        {
            _cancellation = CancellationTokenSource.CreateLinkedTokenSource(workspaceCancellation);
            Token = _cancellation.Token;
            Observation = new(project, null, Empty(IssueSyncState.Pending), null);
        }

        public CancellationToken Token { get; }

        public Task? AvatarInFlight { get; set; }

        public Task? GroupAvatarInFlight { get; set; }

        public Task? IssueAvatarInFlight { get; set; }

        public NativeRepository? Repository { get; set; }

        public DateTimeOffset MetadataAt { get; set; }

        public string? MetadataFingerprint { get; set; }

        public bool DeferContent { get; set; }

        public ProjectObservation Observation { get; set; }

        public DateTimeOffset Due { get; set; } = DateTimeOffset.MinValue;

        public Task? InFlight { get; set; }

        public bool RenewalRetried { get; set; }

        public string? CredentialFingerprint { get; set; }

        public Guid? CredentialId { get; set; }

        public void Dispose()
        {
            _cancellation.Cancel();
            _cancellation.Dispose();
        }
    }
}