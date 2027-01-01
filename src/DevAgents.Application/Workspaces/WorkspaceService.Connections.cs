// -----------------------------------------------------------------------
// <copyright file="WorkspaceService.Connections.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text;

using DevAgents.Application.Chat;
using DevAgents.Application.Connections;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;
using DevAgents.Application.Projects;
using DevAgents.Application.Tasks;

using Microsoft.Extensions.Logging;

namespace DevAgents.Application.Workspaces;

public sealed partial class WorkspaceService
{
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
            var staleReviews = entry.Reviews is { } cachedReviews
                ? (cachedReviews.State == IssueSyncState.Fresh
                    ? cachedReviews with { State = IssueSyncState.Stale, }
                    : cachedReviews) with
                {
                    Reviews = cachedReviews.Reviews.Where(review => review.PullRequest.IsOpen).ToArray(),
                }
                : null;
            lock (publicationGate)
            {
                read.Slot.Observation = new(project, entry.Guidance, Reevaluate(staleIssues), entry.Diagnostic)
                { Presentation = entry.Presentation, IsStartupPreview = startupPreview, Setup = entry.Setup, Reviews = staleReviews, };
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
        _cachedCredentialSecrets = null;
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
}