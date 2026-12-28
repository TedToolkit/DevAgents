// -----------------------------------------------------------------------
// <copyright file="WorkspaceService.Refresh.cs" company="TedToolkit">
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
using DevAgents.Application.Issues;
using DevAgents.Application.Projects;
using DevAgents.Application.Tasks;

using Microsoft.Extensions.Logging;

namespace DevAgents.Application.Workspaces;

public sealed partial class WorkspaceService
{
    private ConcurrentDictionary<(Guid CredentialId, string Path), GroupAvatarRead> _groupAvatarReads = [];

    private ConcurrentDictionary<AccountVerificationKey, Lazy<Task<AccountVerification>>> _accountVerificationReads = [];

    private ConnectionCatalog _catalog = ConnectionCatalog.Empty();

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
        ReviewObservation? reviewObservation = null;
        var prior = slot.Observation.Issues;
        var priorReviews = slot.Observation.Reviews;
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
            var reviewsTask = RefreshReviewsAsync(projectProvider, project, repository, connection, slot, priorReviews,
                startedAt, token, cancellationToken);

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

            reviewObservation = await reviewsTask.ConfigureAwait(false);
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
        IManagedIssueUnitOfWork? objectClaim = null;
        if (managedObjects is not null && observation.State == IssueSyncState.Fresh)
        {
            try
            {
                objectClaim = await managedObjects.BeginUnitOfWorkAsync(project.ProjectStateId, project.Identity,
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
                    await objectClaim.CommitAsync(objectClaim.Data.ObserveIssues(currentObservation.Issues), CancellationToken.None)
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
            var currentReviews = reviewObservation ?? slot.Observation.Reviews;
            slot.Observation = new(registration, guidance, currentObservation, localDiagnostic)
            { Presentation = slot.Observation.Presentation, Setup = effectiveSetup, Reviews = currentReviews, };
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
            if (token is not null && _workspaceCancellation is { } workspaceLifetime)
            {
                if (currentObservation.State == IssueSyncState.Fresh)
                {
                    var avatars = LoadIssueAccountAvatarsAsync(slot, registration, connection, token, currentObservation,
                        _issueAvatarReads, workspaceLifetime.Token);
                    slot.IssueAvatarInFlight = avatars;
                    TrackFlight(avatars);
                }

                if (currentReviews?.State == IssueSyncState.Fresh)
                {
                    var reviewAvatars = LoadReviewAccountAvatarsAsync(slot, registration, connection, token, currentReviews,
                        _issueAvatarReads, workspaceLifetime.Token);
                    TrackFlight(reviewAvatars);
                }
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

    private static IEnumerable<NativeAccount> ReviewAccounts(ReviewObservation observation)
    {
        return observation.Reviews.SelectMany(item =>
                item.PullRequest.Reviewers.Concat(item.PullRequest.Assignees).Append(item.PullRequest.Author).OfType<NativeAccount>())
            .Where(account => account.AvatarUrl is not null).DistinctBy(account => account.AvatarUrl!.OriginalString);
    }

    private async Task<ReviewObservation> RefreshReviewsAsync(IProjectProvider projectProvider, ProjectRegistration project,
        NativeRepository repository, CatalogConnection connection, RefreshSlot slot, ReviewObservation? priorReviews,
        DateTimeOffset startedAt, string token, CancellationToken cancellationToken)
    {
        try
        {
            var accumulated = new List<NativePullRequest>();
            IReadOnlyList<ObservedReview> observed = Array.Empty<ObservedReview>();
            await foreach (var batch in projectProvider
                .StreamOpenPullRequestsAsync(project.Identity.ApiBaseUri, repository.Id, token, cancellationToken)
                .ConfigureAwait(false))
            {
                if (batch.Count == 0)
                {
                    continue;
                }

                accumulated.AddRange(batch.Where(item => item.IsOpen));
                observed = ReviewIntake.Observe(accumulated, project);
                if (priorReviews?.FinishedAt is null)
                {
                    await PublishObservationAsync(slot, project, connection, token, current => current with
                    {
                        Reviews = new(IssueSyncState.Pending, observed, startedAt, null, null, null),
                    }, cancellationToken).ConfigureAwait(false);
                }
            }

            return new(IssueSyncState.Fresh, observed, startedAt, DateTimeOffset.UtcNow, null, null)
            { AccountAvatars = priorReviews?.AccountAvatars, };
        }
        catch (ProviderReadException exception) when (!exception.AuthorityInvalid)
        {
            var retry = exception.RetryAt
                ?? (exception.Transient ? DateTimeOffset.UtcNow.Add(_workspaceOptions.TransientRetryDelay) : null);
            return exception.Transient && priorReviews?.FinishedAt is not null
                ? priorReviews with { State = IssueSyncState.Stale, Diagnostic = exception.Message, RetryAt = retry, }
                : new(IssueSyncState.Unavailable, [], null, null, retry, exception.Message);
        }
        catch (Exception exception) when (exception is not ProviderReadException and not OperationCanceledException
            && exception is (IOException or InvalidOperationException or ArgumentException or HttpRequestException
                or TimeoutException or InvalidDataException))
        {
            const string message = "Review synchronization could not complete. Refresh to retry.";
            return priorReviews?.FinishedAt is not null
                ? priorReviews with { State = IssueSyncState.Stale, Diagnostic = message, }
                : new(IssueSyncState.Unavailable, [], null, null, null, message);
        }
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

    private async Task LoadReviewAccountAvatarsAsync(RefreshSlot slot, ProjectRegistration project, CatalogConnection connection,
        string token, ReviewObservation observation, ConcurrentDictionary<(Guid CredentialId, string Url), Lazy<Task<string?>>> reads,
        CancellationToken workspaceToken)
    {
        try
        {
            var accounts = ReviewAccounts(observation).ToArray();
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
                if (current.Reviews is null)
                {
                    return current;
                }

                var urls = ReviewAccounts(current.Reviews).Select(account => account.AvatarUrl!.OriginalString).ToHashSet();
                var previous = current.Reviews.AccountAvatars;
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

                return current with { Reviews = current.Reviews with { AccountAvatars = avatars, }, };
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
        var reviews = slot.CredentialId == credentialId ? observation.Reviews : null;
        var snapshot = new CachedProjectObservation(project.Identity, observation.Guidance, issues, observation.Diagnostic,
            credentialId)
        { Presentation = observation.Presentation, Setup = observation.Setup, Reviews = reviews, };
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

    private sealed record AccountVerification(NativeAccount Account, DateTimeOffset VerifiedAt);
}