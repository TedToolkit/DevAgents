// -----------------------------------------------------------------------
// <copyright file="WorkspaceService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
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
    IManagedIssueRepository? managedObjects = null, IGitHubDeviceAuthClient? githubDeviceAuth = null,
    ITaskRepository? catalogTasks = null, IOptions<WorkspaceServiceOptions>? workspaceOptions = null,
    IOptions<ProviderClientOptions>? providerOptions = null, IOptions<FileLockOptions>? fileLockOptions = null,
    TaskPreviewStore? taskPreviews = null, IProjectSetupStore? setupStore = null)
    : IWorkspaceService, IDisposable
{
    private readonly WorkspaceServiceOptions _workspaceOptions = workspaceOptions?.Value ?? new();

    private readonly FileLockOptions _fileLockOptions = fileLockOptions?.Value ?? new();

    private readonly ProviderClientOptions _providerOptions = providerOptions?.Value ?? new();

    private readonly ConnectionService _connections = new(catalogStore, credentials, providers, githubDeviceAuth,
        providerOptions?.Value, fileLockOptions?.Value);

    private readonly WorkspaceScopeSettingsCoordinator _scopeSettings = new(history);

    private readonly WorkspaceSetupCoordinator _setup = new(git, setupStore);

    private readonly SemaphoreSlim _gate = new(1);

    private readonly SemaphoreSlim _refreshConcurrency = CreateConcurrencyGate(
        (workspaceOptions?.Value ?? new()).MaxRefreshConcurrency);

    private readonly SemaphoreSlim _metadataConcurrency = CreateConcurrencyGate(
        (workspaceOptions?.Value ?? new()).MaxMetadataConcurrency);

    private readonly SemaphoreSlim _avatarConcurrency = CreateConcurrencyGate(
        (workspaceOptions?.Value ?? new()).MaxAvatarConcurrency);

    public async Task<IReadOnlyList<string>> ListBranchesAsync(RepositoryIdentity identity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var state = State;
        var project = state.Projects.FirstOrDefault(item => item.Registration.Identity == identity);
        if (project is null)
        {
            return Array.Empty<string>();
        }

        var location = ProjectLocation(state, identity);
        var discovered = await git.ListBranchesAsync(location.Checkout, cancellationToken).ConfigureAwait(false);
        var result = new List<string>(discovered.Count + 1);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(project.Registration.LastKnownDefaultBranch)
            && seen.Add(project.Registration.LastKnownDefaultBranch))
        {
            result.Add(project.Registration.LastKnownDefaultBranch);
        }

        foreach (var branch in discovered)
        {
            if (!string.IsNullOrWhiteSpace(branch) && seen.Add(branch))
            {
                result.Add(branch);
            }
        }

        return result;
    }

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

    private (long Revision, string[] Secrets)? _cachedCredentialSecrets;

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
        if (!await TryEnterWorkspaceAsync(CancellationToken.None).ConfigureAwait(false))
        {
            return;
        }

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
            if (selection?.ExpectedIdentity is { } expected && expected != identity)
            {
                throw new InvalidOperationException("The created repository identity changed. Check the provider.");
            }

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

    private void ReplaceSlot(ProjectRegistration project)
    {
        project = _document?.Manifest.Projects.FirstOrDefault(item => item.Identity == project.Identity) ?? project;
        if (_slots.Remove(project.Identity, out var previous))
        {
            previous.Dispose();
        }

        _slots.Add(project.Identity, new(project, _workspaceCancellation?.Token ?? CancellationToken.None));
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

    /// <summary>Flows the captured owner through nested workflow reads and background continuations.</summary>
    private readonly AsyncLocal<ReviewOwner?> _bulkReviewOwner = new();

    private sealed record ReviewOwner(BulkActionTarget Target, WorkspaceState State, ConnectionCatalog Catalog);

    internal WorkspaceState ReviewState
    {
        get
        {
            return _bulkReviewOwner.Value?.State ?? State;
        }
    }

    internal async Task<ReviewWorkspaceState> WithReviewOwnerAsync(BulkActionTarget target,
        Func<Task<ReviewWorkspaceState>> operation, CancellationToken cancellationToken)
    {
        var previous = _bulkReviewOwner.Value;
        var owner = new ReviewOwner(target, State, _catalog);
        if (target.IsAggregate && target.WorkspaceRoot is { } root && !WorkspacePaths.SamePath(root, owner.State.Root))
        {
            using var catalog = CreateCatalogWorkspace();
            await catalog.OpenCatalogAsync(root, cancellationToken, honorCachedInterval: true).ConfigureAwait(false);
            owner = new(target, catalog.State, catalog._catalog);
        }

        _bulkReviewOwner.Value = owner;
        try
        {
            _ = ReviewLocation(target.Project);
            return await operation().ConfigureAwait(false);
        }
        finally
        {
            _bulkReviewOwner.Value = previous;
        }
    }

    internal (Guid WorkspaceId, Guid ProjectStateId, string Checkout) ReviewLocation(RepositoryIdentity project)
    {
        var state = ReviewState;
        if (_bulkReviewOwner.Value?.Target is { } owner
            && (owner.Project != project || !WorkspacePaths.SamePath(owner.WorkspaceRoot, state.Root)
                || owner.ProjectStateId is not { } id || id == Guid.Empty
                || state.Manifest?.Projects.FirstOrDefault(item => item.Identity == project)?.ProjectStateId != id))
        {
            throw new KeyNotFoundException("The selected Review workspace changed.");
        }

        return ProjectLocation(state, project);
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

    private async Task<bool> TryEnterWorkspaceAsync(CancellationToken cancellationToken)
    {
        // Window cleanup and queued selection changes can outlive the service.
        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (ObjectDisposedException) when (_catalogLifetime.IsCancellationRequested)
        {
            return false;
        }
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

        private int _disposed;

        public RefreshSlot(ProjectRegistration project, in CancellationToken workspaceCancellation)
        {
            WorkspaceToken = workspaceCancellation;
            _cancellation = CancellationTokenSource.CreateLinkedTokenSource(workspaceCancellation);
            Token = _cancellation.Token;
            Observation = new(project, null, Empty(IssueSyncState.Pending), null);
        }

        public CancellationToken WorkspaceToken { get; }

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
            // A refresh rebuild and workspace shutdown may retire the same slot.
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                _cancellation.Cancel();
            }
            finally
            {
                _cancellation.Dispose();
            }
        }
    }
}