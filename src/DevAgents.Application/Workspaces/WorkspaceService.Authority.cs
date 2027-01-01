// -----------------------------------------------------------------------
// <copyright file="WorkspaceService.Authority.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

using DevAgents.Application.BulkActions;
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

    internal async Task<string?> TryReadProjectTokenAsync(RepositoryIdentity project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        var owner = _bulkReviewOwner.Value;
        var registration = owner?.State is { } state
            ? state.Manifest?.Projects.FirstOrDefault(item => item.Identity == project)
            : _slots.Values.FirstOrDefault(item => item.Observation.Registration.Identity == project)?.Observation.Registration;
        if (registration?.ConnectionId is not { } connectionId)
        {
            return null;
        }

        var connection = (owner?.Catalog ?? _catalog).Connections.FirstOrDefault(item => item.Id == connectionId);
        if (connection is null)
        {
            return null;
        }

        var credential = await _connections.ReadCredentialAsync(connection, cancellationToken).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(credential?.Token) ? null : credential.Token;
    }

    internal async Task EnsureTaskIssuesFreshAsync(Guid projectStateId, RepositoryIdentity project, CancellationToken cancellationToken)
    {
        IssueObservation CurrentIssues()
        {
            return State.Projects.SingleOrDefault(item => item.Registration.ProjectStateId == projectStateId
                    && item.Registration.Identity == project)?.Issues
                ?? throw new InvalidOperationException("The selected Project changed. Reopen the Task to retry.");
        }

        // A provider backoff belongs to the queue. Do not hold a project writer while waiting.
        while (CurrentIssues() is { State: not IssueSyncState.Fresh, } current)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var delay = current.RetryAt - DateTimeOffset.UtcNow;
            if (delay is { TotalSeconds: > 0, } backoff)
            {
                await Task.Delay(backoff, cancellationToken).ConfigureAwait(false);
                continue;
            }

            await RefreshAsync(project, cancellationToken).ConfigureAwait(false);
            var issues = CurrentIssues();
            if (issues.State != IssueSyncState.Fresh && issues.RetryAt is null)
            {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(issues.Diagnostic)
                    ? "Issue synchronization finished without a verified observation." : issues.Diagnostic);
            }
        }
    }

    internal async Task<TaskWorkspaceContext> CaptureTaskContextAsync(RepositoryIdentity identity,
        IReadOnlyList<TaskIssueSelection> selection, CancellationToken cancellationToken, string? expectedTarget = null,
        string? dispatchTarget = null, TaskDispatchSources? dispatchSources = null)
    {
        var contexts = await CaptureTaskContextsAsync(identity, selection, cancellationToken, expectedTarget is not null,
            dispatchTarget, dispatchSources)
            .ConfigureAwait(false);
        if (contexts.Count != 1 || (expectedTarget is not null && contexts[0].Target.Branch != expectedTarget))
        {
            throw new InvalidOperationException("The selected Issues must share a verified target branch.");
        }

        return contexts[0];
    }

    internal Task<TaskWorkspaceContext> CaptureManualTaskContextAsync(RepositoryIdentity identity,
        string? targetBranch, in CancellationToken cancellationToken)
    {
        return WithVerifiedRepositoryAuthorityAsync(identity, null, async (authority, ct) =>
        {
            var snapshot = authority.Snapshot;
            var branch = string.IsNullOrWhiteSpace(targetBranch) ? authority.Repository.DefaultBranch : targetBranch.Trim();
            var target = await ReadBranchAsync(
                authority.Directory, snapshot.Registration, branch, authority.Token, ct, authority.Repository.FullName)
                .ConfigureAwait(false);
            return new TaskWorkspaceContext(
                snapshot.Document.Manifest.WorkspaceId,
                snapshot.Root,
                snapshot.Registration,
                snapshot.Slot,
                AuthorityFingerprint(authority.Connection, authority.Credential),
                authority.Connection.CredentialId,
                authority.Directory,
                [],
                target,
                authority.Repository.DefaultBranch);
        }, cancellationToken);
    }

    private sealed record VerifiedRepositoryAuthority(
        AuthoritySnapshot Snapshot,
        CatalogConnection Connection,
        string Token,
        HostCredential Credential,
        NativeRepository Repository,
        string Directory);

    private async Task<T> WithVerifiedRepositoryAuthorityAsync<T>(
        RepositoryIdentity identity,
        Guid? expectedWorkspaceOrProjectStateId,
        Func<VerifiedRepositoryAuthority, CancellationToken, Task<T>> action,
        CancellationToken cancellationToken,
        Action<AuthoritySnapshot>? validateSnapshot = null)
    {
        var snapshot = await CaptureAuthoritySnapshotAsync(identity, expectedWorkspaceOrProjectStateId, cancellationToken)
            .ConfigureAwait(false);
        validateSnapshot?.Invoke(snapshot);
        var root = snapshot.Root;
        var document = snapshot.Document;
        var registration = snapshot.Registration;
        var connection = snapshot.Connection;

        var catalogClaim = await _connections.ClaimAsync(cancellationToken).ConfigureAwait(false);
        await using var catalogLifetime = catalogClaim.ConfigureAwait(false);
        var manifestClaim = await manifests.ClaimAsync(root, cancellationToken).ConfigureAwait(false);
        await using var manifestLifetime = manifestClaim.ConfigureAwait(false);
        await VerifyRegistrationAsync(root, document.Manifest.WorkspaceId, registration, cancellationToken).ConfigureAwait(false);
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
        return await action(new(snapshot, connection, token, credential, repository, directory), cancellationToken)
            .ConfigureAwait(false);
    }

    private sealed record AuthoritySnapshot(
        string Root,
        WorkspaceDocument Document,
        ProjectRegistration Registration,
        RefreshSlot Slot,
        IssueObservation CachedIssues,
        CatalogConnection Connection);

    private async Task<AuthoritySnapshot> CaptureAuthoritySnapshotAsync(
        RepositoryIdentity identity, Guid? expectedWorkspaceOrProjectStateId, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var manifest = RequireManifest();
            var registration = Project(identity);
            if (expectedWorkspaceOrProjectStateId is { } expectedId
                && manifest.WorkspaceId != expectedId && registration.ProjectStateId != expectedId)
            {
                throw new InvalidOperationException("The selected Project changed.");
            }

            await ReloadCatalogAsync(cancellationToken).ConfigureAwait(false);
            var slot = _slots[identity];
            var connection = BoundConnection(registration) ?? throw new InvalidOperationException("Reconnect the repository Connection.");
            return new(_root!, _document!, registration, slot, slot.Observation.Issues, connection);
        }
        finally
        {
            ReleaseGate();
        }
    }

    private async Task<(ProjectRegistration Registration, CatalogConnection Connection)> CaptureTaskAuthoritySnapshotAsync(
        TaskWorkspaceContext context, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await ReloadCatalogAsync(cancellationToken).ConfigureAwait(false);
            RequireCurrentTaskRegistration(context);

            var registration = Project(context.Registration.Identity);
            var connection = BoundConnection(registration) ?? throw new InvalidOperationException("Reconnect the repository Connection.");
            return (registration, connection);
        }
        finally
        {
            ReleaseGate();
        }
    }

    private void RequireCurrentTaskRegistration(TaskWorkspaceContext context)
    {
        if (_root == context.Root && _document?.Manifest.WorkspaceId == context.WorkspaceId
            && _slots.TryGetValue(context.Registration.Identity, out var current) && ReferenceEquals(current, context.Slot)
            && Project(context.Registration.Identity) == context.Registration)
        {
            return;
        }

        throw new InvalidOperationException("The selected Workspace or Project changed.");
    }

    private async Task VerifyAuthorityStillMatchesAsync(TaskWorkspaceContext context, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireCurrentTaskRegistration(context);
        }
        finally
        {
            ReleaseGate();
        }
    }

    internal Task<TaskProjectReadSnapshot> CaptureTaskReadSnapshotAsync(RepositoryIdentity identity,
        IReadOnlyCollection<string> targetBranches, IReadOnlyCollection<TaskIssueSelection> sourceSelections,
        in CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(targetBranches);
        ArgumentNullException.ThrowIfNull(sourceSelections);
        return WithVerifiedRepositoryAuthorityAsync(identity, null, async (authority, ct) =>
        {
            var snapshot = authority.Snapshot;
            var issues = await Provider(identity.Provider)
                .ListIssuesAsync(identity.ApiBaseUri, identity.RepositoryId, authority.Token, ct).ConfigureAwait(false);
            var fresh = IssueIntake.Observe(issues, snapshot.Registration);
            var branches = new Dictionary<string, TaskBranchContext>(StringComparer.Ordinal);
            foreach (var branch in targetBranches.Distinct(StringComparer.Ordinal))
            {
                branches[branch] = await ReadBranchAsync(
                    authority.Directory, snapshot.Registration, branch, authority.Token, ct).ConfigureAwait(false);
            }

            var discussions = new Dictionary<long, NativeIssueDiscussion>();
            var freshById = fresh.ToDictionary(item => item.Issue.Id);
            foreach (var id in sourceSelections.Select(item => item.IssueId).Distinct())
            {
                if (!freshById.TryGetValue(id, out var observed))
                {
                    continue;
                }

                discussions[observed.Issue.Id] = await ReadDiscussionAsync(
                    identity, observed.Issue, authority.Token, ct).ConfigureAwait(false);
            }

            var fingerprint = AuthorityFingerprint(authority.Connection, authority.Credential);
            var workspaceId = snapshot.Document.Manifest.WorkspaceId;
            var credentialId = authority.Connection.CredentialId;
            var defaultBranch = authority.Repository.DefaultBranch;
            var cachedIssues = snapshot.CachedIssues;
            var root = snapshot.Root;
            var registration = snapshot.Registration;
            var slot = snapshot.Slot;
            var directory = authority.Directory;
            return new TaskProjectReadSnapshot(discussions, (task, data) =>
            {
                var selection = task.Current.Sources.Select(item => item.Source).ToArray();
                if (selection.Length == 0 || selection.Select(item => item.IssueId).Distinct().Count() != selection.Length)
                {
                    throw new InvalidOperationException("Select one or more distinct eligible Issues.");
                }

                var dispatch = data is null ? null : TaskDispatchSources.Create(task, data, registration);
                SelectedSources(cachedIssues, selection, dispatch);
                var sources = SelectSources(fresh, selection, dispatch);
                if (!branches.TryGetValue(task.Current.TargetBranch, out var branch))
                {
                    throw new InvalidOperationException("The target branch cannot be verified.");
                }

                if (branch.Diagnostic is { } diagnostic)
                {
                    throw new InvalidOperationException(diagnostic);
                }

                return new TaskWorkspaceContext(workspaceId, root, registration, slot,
                    fingerprint, credentialId, directory, sources, branch, defaultBranch, dispatch);
            });
        }, cancellationToken);
    }

    internal Task<IReadOnlyList<TaskWorkspaceContext>> CaptureTaskContextsAsync(RepositoryIdentity identity,
        IReadOnlyList<TaskIssueSelection> selection, in CancellationToken cancellationToken, bool groupByIssueBranch = true,
        string? dispatchTarget = null, TaskDispatchSources? dispatchSources = null, BulkIssueGroup? bulk = null)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if (selection.Count == 0 || selection.Select(item => item.IssueId).Distinct().Count() != selection.Count)
        {
            throw new InvalidOperationException("Select one or more distinct eligible Issues.");
        }

        return WithVerifiedRepositoryAuthorityAsync<IReadOnlyList<TaskWorkspaceContext>>(identity, null, async (authority, ct) =>
        {
            var snapshot = authority.Snapshot;
            var issues = await Provider(identity.Provider)
                .ListIssuesAsync(identity.ApiBaseUri, identity.RepositoryId, authority.Token, ct).ConfigureAwait(false);
            var fresh = IssueIntake.Observe(issues, snapshot.Registration);
            if (bulk is not null)
            {
                var cached = snapshot.CachedIssues;
                selection = bulk.Revalidate(selection, cached.Issues, cached.State, snapshot.Registration.LastKnownDefaultBranch);
                selection = bulk.Revalidate(selection, fresh, IssueSyncState.Fresh, authority.Repository.DefaultBranch);
            }

            var sources = SelectSources(fresh, selection, dispatchSources);
            var groups = sources.GroupBy(source => groupByIssueBranch
                ? IssueTargetBranch.Resolve(source.Issue, authority.Repository.DefaultBranch)
                : (dispatchTarget ?? authority.Repository.DefaultBranch, null));
            var contexts = new List<TaskWorkspaceContext>();
            foreach (var group in groups)
            {
                var (branch, diagnostic) = group.Key;
                var target = diagnostic is null
                    ? await ReadBranchAsync(authority.Directory, snapshot.Registration, branch, authority.Token, ct,
                        groupByIssueBranch || dispatchTarget is not null ? authority.Repository.FullName : null).ConfigureAwait(false)
                    : new TaskBranchContext(branch, "", new Dictionary<string, string>(), diagnostic);
                contexts.Add(new(snapshot.Document.Manifest.WorkspaceId, snapshot.Root, snapshot.Registration,
                    snapshot.Slot,
                    AuthorityFingerprint(authority.Connection, authority.Credential),
                    authority.Connection.CredentialId, authority.Directory, group.ToArray(), target,
                    groupByIssueBranch || dispatchTarget is not null ? authority.Repository.DefaultBranch : null, dispatchSources));
            }

            return contexts;
        }, cancellationToken, snapshot =>
        {
            if (dispatchTarget is not null && snapshot.CachedIssues.State != IssueSyncState.Fresh)
            {
                throw new ProviderReadException("Issue synchronization resumed.", false, true, DateTimeOffset.UtcNow.AddSeconds(1));
            }

            if (bulk is not null)
            {
                return;
            }

            SelectedSources(snapshot.CachedIssues, selection, dispatchSources);
        });
    }

    internal async Task<T> WithLocalChatProjectAsync<T>(ChatContext context, string? targetBranch,
        Func<ChatProjectContext, CancellationToken, Task<T>> action, CancellationToken cancellationToken,
        bool includeGuidance = true)
    {
        var state = State;
        var manifest = state.Manifest ?? throw new InvalidOperationException("Open a workspace first.");
        var observation = state.Projects.FirstOrDefault(item => item.Registration.Identity == context.Project)
            ?? throw new InvalidOperationException("The project is no longer registered.");
        var registration = observation.Registration;
        if (manifest.WorkspaceId != context.WorkspaceId && registration.ProjectStateId != context.WorkspaceId)
        {
            throw new InvalidOperationException("The selected Project changed.");
        }

        var root = state.Root ?? throw new InvalidOperationException("Open a workspace first.");
        var directory = WorkspacePaths.Resolve(root, registration.CheckoutPath);
        var branch = string.IsNullOrWhiteSpace(targetBranch) ? registration.LastKnownDefaultBranch : targetBranch;
        IReadOnlyDictionary<string, string> guidance = new Dictionary<string, string>();
        string? targetRevision = null;
        var setup = observation.Setup;
        if (includeGuidance)
        {
            if (setup is null || !string.Equals(setup.Branch, branch, StringComparison.Ordinal))
            {
                var savedSetup = setupStore is null
                    ? null
                    : await setupStore.ReadAsync(directory, cancellationToken).ConfigureAwait(false);
                setup = await git.InspectProjectSetupAsync(directory, branch, branch, savedSetup, cancellationToken,
                    registration.LastKnownDefaultBranch, registration.RemoteName, registration.Identity.Provider).ConfigureAwait(false);
            }

            if (setup is { RevisionAvailable: true, })
            {
                var contextMap = ProjectContextMapBuilder.BuildPromptContext(setup, ProjectContextRole.Chat);
                guidance = new Dictionary<string, string>(StringComparer.Ordinal) { [".devagents/context-map.md"] = contextMap, };
                targetRevision = setup.Revision;
            }
        }

        var issues = observation.Issues.Issues.Select(item => item.Issue).ToArray();
        var repositoryName = string.IsNullOrWhiteSpace(registration.LastKnownFullName)
            ? $"{registration.Identity.Provider} #{registration.Identity.RepositoryId}"
            : registration.LastKnownFullName;
        var authority = ChatProjectData.Digest(
            FormattableString.Invariant($"local|{registration.ProjectStateId:N}|{directory}|{registration.RemoteName}"));
        var captured = new ChatProjectContext(directory, repositoryName, branch, guidance, issues, authority,
            targetRevision, null, setup);
        return await action(captured, cancellationToken).ConfigureAwait(false);
    }

    internal Task<T> WithChatProjectAsync<T>(ChatContext context, string? targetBranch,
        Func<ChatProjectContext, string, CancellationToken, Task<T>> action, in CancellationToken cancellationToken,
        bool includeGuidance = true, long? discussionIssueId = null)
    {
        return WithVerifiedRepositoryAuthorityAsync(context.Project, context.WorkspaceId, async (authority, ct) =>
        {
            var registration = authority.Snapshot.Registration;
            var branch = targetBranch ?? authority.Repository.DefaultBranch;
            IReadOnlyDictionary<string, string> guidance = new Dictionary<string, string>();
            string? targetRevision = null;
            ProjectSetupObservation? setup = null;
            if (includeGuidance)
            {
                var target = await ReadBranchAsync(authority.Directory, registration, branch, authority.Token, ct,
                        authority.Repository.FullName)
                    .ConfigureAwait(false);
                if (target.Diagnostic is { } diagnostic)
                {
                    throw new InvalidOperationException(diagnostic);
                }

                guidance = target.Guidance;
                targetRevision = target.Revision;
                setup = target.Setup;
            }

            var issues = await Provider(context.Project.Provider)
                .ListIssuesAsync(context.Project.ApiBaseUri, context.Project.RepositoryId, authority.Token, ct)
                .ConfigureAwait(false);
            NativeIssueDiscussion? discussion = null;
            if (discussionIssueId is { } issueId)
            {
                var issue = issues.SingleOrDefault(item => item.Id == issueId)
                    ?? throw new InvalidOperationException("The selected native Issue is unavailable.");
                discussion = await ReadDiscussionAsync(context.Project, issue, authority.Token, ct).ConfigureAwait(false);
            }

            var binding = FormattableString.Invariant(
                $"{authority.Connection.Id:N}|{authority.Connection.CredentialId:N}|{authority.Connection.AccountId}");
            var digest = ChatProjectData.Digest(
                $"{binding}|{AuthorityFingerprint(authority.Connection, authority.Credential)}|{authority.Directory}|{registration.RemoteName}");
            var captured = new ChatProjectContext(authority.Directory, authority.Repository.FullName, branch, guidance, issues,
                digest, targetRevision, discussion, setup);
            return await action(captured, authority.Token, ct).ConfigureAwait(false);
        }, cancellationToken);
    }

    internal async Task CheckChatTextAsync(ChatContext context, string text, CancellationToken cancellationToken)
    {
        var catalogClaim = await _connections.ClaimAsync(cancellationToken).ConfigureAwait(false);
        await using var catalogLifetime = catalogClaim.ConfigureAwait(false);
        await CheckChatTextWhileAuthorityHeldAsync(context, text, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Checks content against the current Workspace scope and Connection credentials.</summary>
    /// <returns><placeholder>A <see cref="Task"/> representing the asynchronous operation.</placeholder></returns>
    internal async Task CheckChatTextWhileAuthorityHeldAsync(ChatContext context, string text, CancellationToken cancellationToken)
    {
        CheckChatScope(context);
        await CheckHostChatCredentialsAsync(text, cancellationToken).ConfigureAwait(false);
    }

    private void CheckChatScope(ChatContext context)
    {
        var manifest = State.Manifest ?? throw new InvalidOperationException("Open a workspace first.");
        if (manifest.Projects.FirstOrDefault(item => item.Identity == context.Project) is { } registration
            && (manifest.WorkspaceId == context.WorkspaceId || registration.ProjectStateId == context.WorkspaceId))
        {
            return;
        }

        throw new InvalidOperationException("The selected Workspace or Project changed.");
    }

    internal async Task CheckAggregateChatTextAsync(string text, CancellationToken cancellationToken)
    {
        var catalogClaim = await _connections.ClaimAsync(cancellationToken).ConfigureAwait(false);
        await using var lifetime = catalogClaim.ConfigureAwait(false);
        await CheckHostChatCredentialsAsync(text, cancellationToken).ConfigureAwait(false);
    }

    internal async Task<string> ReadSafePreviewAsync(ChatContext? context, string text, CancellationToken cancellationToken)
    {
        var claim = await _connections.ClaimAsync(cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        if (context is not null)
        {
            CheckChatScope(context);
        }

        var length = await CheckHostChatCredentialsAsync(text, cancellationToken, true).ConfigureAwait(false);
        return text[..length];
    }

    private async Task<int> CheckHostChatCredentialsAsync(string text, CancellationToken cancellationToken, bool preview = false)
    {
        var catalog = await _connections.ReadAsync(cancellationToken).ConfigureAwait(false);
        var cached = _cachedCredentialSecrets;
        string[] secrets;
        if (cached is { } hit && hit.Revision == catalog.Revision)
        {
            secrets = hit.Secrets;
        }
        else
        {
            var collected = new List<string>();
            foreach (var connection in catalog.Connections)
            {
                var credential = await credentials.ReadAsync(connection.CredentialId, cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(credential?.Token))
                {
                    collected.Add(credential.Token);
                }

                if (!string.IsNullOrWhiteSpace(credential?.RefreshToken))
                {
                    collected.Add(credential.RefreshToken);
                }
            }

            secrets = collected.ToArray();
            _cachedCredentialSecrets = (catalog.Revision, secrets);
        }

        var length = text.Length;
        foreach (var secret in secrets)
        {
            if (text.Contains(secret, StringComparison.Ordinal))
            {
                throw new InvalidDataException("Chat content contains a host credential.");
            }

            // Withhold any trailing credential prefix, including a token split across runtime events.
            if (preview)
            {
                for (var size = Math.Min(secret.Length - 1, text.Length); size > text.Length - length; size--)
                {
                    if (text.AsSpan().EndsWith(secret.AsSpan(0, size), StringComparison.Ordinal))
                    {
                        length = text.Length - size;
                        break;
                    }
                }
            }
        }

        return length;
    }

    internal Task<TaskBranchContext> ReadTaskBranchAsync(TaskWorkspaceContext context, string branch,
        in CancellationToken cancellationToken)
    {
        return WithTaskAuthorityAsync(context, (token, _, cancellation) =>
            ReadBranchAsync(context.WorkingDirectory, context.Registration, branch, token, cancellation), cancellationToken);
    }

    internal Task<PlanningCheckout> OpenPlanningCheckoutAsync(string checkout, string revision, in CancellationToken cancellationToken)
    {
        return git.OpenPlanningCheckoutAsync(checkout, revision, cancellationToken);
    }

    internal Task<PlanningCheckout> OpenPlanningCheckoutAsync(TaskWorkspaceContext context, in CancellationToken cancellationToken)
    {
        return git.OpenPlanningCheckoutAsync(context.WorkingDirectory, context.Target.Revision, cancellationToken);
    }

    internal async Task CommitTaskContextAsync(TaskWorkspaceContext context, IReadOnlyDictionary<string, string> targets,
        Func<CancellationToken, Task> commit, CancellationToken cancellationToken,
        IReadOnlyList<NativeIssueDiscussion>? discussions = null, bool dispatch = false)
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
                    if (dispatch)
                    {
                        throw new ProviderReadException("The target branch advanced during validation.", false, true,
                            DateTimeOffset.UtcNow.AddSeconds(1));
                    }

                    throw new InvalidOperationException("A Task target changed during preparation. Refresh and retry.");
                }
            }

            foreach (var discussion in discussions ?? [])
            {
                var source = sources.SingleOrDefault(item => item.Reference == discussion.Source)
                    ?? throw new InvalidOperationException("An Issue discussion source was superseded.");
                var verified = await ReadDiscussionAsync(context.Registration.Identity, source.Issue, token, cancellation, dispatch)
                    .ConfigureAwait(false);
                if (!verified.IsAvailable || !discussion.IsAvailable || verified.Digest != discussion.Digest)
                {
                    throw new TaskSourceChangedException("Native Issue discussion changed during Task preparation. Analyze again.");
                }
            }

            await commit(cancellation).ConfigureAwait(false);
            return true;
        }, cancellationToken, dispatch && context.Sources.All(source =>
            discussions?.Any(item => item.IsAvailable && item.Source == source.Reference) == true)).ConfigureAwait(false);
    }

    internal Task<IReadOnlyDictionary<long, NativeIssueDiscussion>> ReadTaskDiscussionsAsync(TaskWorkspaceContext context,
        in CancellationToken cancellationToken, bool dispatch = false)
    {
        return WithTaskAuthorityAsync<IReadOnlyDictionary<long, NativeIssueDiscussion>>(context, async (token, sources, cancellation) =>
        {
            var discussions = new Dictionary<long, NativeIssueDiscussion>();
            foreach (var source in sources)
            {
                discussions.Add(source.Issue.Id, await ReadDiscussionAsync(context.Registration.Identity, source.Issue,
                    token, cancellation, dispatch).ConfigureAwait(false));
            }

            return discussions;
        }, cancellationToken, dispatch);
    }

    private async Task<NativeIssueDiscussion> ReadDiscussionAsync(RepositoryIdentity project, NativeIssue issue,
        string token, CancellationToken cancellationToken, bool dispatch = false)
    {
        var source = new TaskIssueSelection(issue.Id, IssueIntake.Revision(issue, project.RepositoryId));
        try
        {
            var provider = Provider(project.Provider);
            var comments = dispatch
                ? await provider.ListIssueCommentsAsync(project.ApiBaseUri, project.RepositoryId, issue.Number, token, cancellationToken)
                    .ConfigureAwait(false)
                : await ReadRetry.ExecuteAsync(() => provider.ListIssueCommentsAsync(project.ApiBaseUri, project.RepositoryId,
                    issue.Number, token, cancellationToken), cancellationToken).ConfigureAwait(false);
            return IssueDiscussionEvidence.Create(source, issue.Author, comments);
        }
        catch (ProviderReadException exception) when (!exception.AuthorityInvalid && !(dispatch && exception.Transient))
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
        CancellationToken cancellationToken, bool verifyDispatchSources = false)
    {
        var (registration, connection) = await CaptureTaskAuthoritySnapshotAsync(context, cancellationToken).ConfigureAwait(false);
        var catalogClaim = await _connections.ClaimAsync(cancellationToken).ConfigureAwait(false);
        await using var catalogLifetime = catalogClaim.ConfigureAwait(false);
        var manifestClaim = await manifests.ClaimAsync(context.Root, cancellationToken).ConfigureAwait(false);
        await using var manifestLifetime = manifestClaim.ConfigureAwait(false);
        await VerifyRegistrationAsync(context.Root, context.WorkspaceId, registration, cancellationToken).ConfigureAwait(false);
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
        var sources = SelectSources(fresh, context.Sources.Select(item => item.Reference).ToArray(),
            verifyDispatchSources ? context.DispatchSources : null);
        if (context.RepositoryDefaultBranch is not null && sources.Any(source =>
                IssueTargetBranch.Resolve(source.Issue, repository.DefaultBranch) != (context.Target.Branch, null)))
        {
            throw new TaskSourceChangedException("An Issue target branch changed during preparation.");
        }

        await VerifyAuthorityStillMatchesAsync(context, cancellationToken).ConfigureAwait(false);
        return await action(token, sources, cancellationToken).ConfigureAwait(false);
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

    private async Task VerifyRegistrationAsync(string root, Guid workspaceId, ProjectRegistration registration,
        CancellationToken cancellationToken)
    {
        // The projection revision covers every checkout. Only this project's registration grants authority here.
        var current = await manifests.ReadAsync(root, cancellationToken).ConfigureAwait(false);
        if (current?.Manifest.WorkspaceId == workspaceId
            && current.Manifest.Projects.SingleOrDefault(item => item.Identity == registration.Identity) == registration)
        {
            return;
        }

        throw new InvalidOperationException("The selected Project registration changed. Reopen the Workspace.");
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

    internal Task<PlanningCheckout> OpenChatPlanningCheckoutAsync(string checkoutDirectory, string revision,
        in CancellationToken cancellationToken)
    {
        return git.OpenPlanningCheckoutAsync(checkoutDirectory, revision, cancellationToken);
    }

    internal Task<IReadOnlyDictionary<string, string>> ReadChatProjectContextFilesAsync(
        string checkoutDirectory,
        string revision,
        IReadOnlyList<string> paths,
        int maxTotalBytes,
        in CancellationToken cancellationToken)
    {
        return git.ReadProjectContextFilesAsync(checkoutDirectory, revision, paths, maxTotalBytes, cancellationToken);
    }

    internal async Task<ProjectSetupObservation> InspectTaskSetupAsync(string directory, ProjectRegistration registration,
        string branch, string revision, CancellationToken cancellationToken)
    {
        var saved = setupStore is null ? null : await setupStore.ReadAsync(directory, cancellationToken).ConfigureAwait(false);
        return await git.InspectProjectSetupAsync(directory, branch, revision, saved, cancellationToken,
            registration.LastKnownDefaultBranch, registration.RemoteName, registration.Identity.Provider).ConfigureAwait(false);
    }

    private async Task<TaskBranchContext> ReadBranchAsync(string directory, ProjectRegistration registration, string branch,
        string token, CancellationToken cancellationToken, string? repositoryFullName = null)
    {
        var identity = registration.Identity;
        try
        {
            string revision;
            try
            {
                revision = await Provider(identity.Provider)
                    .GetTargetRevisionAsync(identity.ApiBaseUri, identity.RepositoryId, branch, token, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (ProviderReadException exception) when (!exception.AuthorityInvalid && !exception.Transient)
            {
                var localRevision = await git.ResolveLocalBranchRevisionAsync(
                        directory, branch, registration.RemoteName, cancellationToken)
                    .ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(localRevision))
                {
                    return new(branch, "", new Dictionary<string, string>(), "The target branch cannot be verified.");
                }

                revision = localRevision;
            }

            var setup = await InspectTaskSetupAsync(directory, registration, branch, revision, cancellationToken).ConfigureAwait(false);
            if (repositoryFullName is not null && !setup.RevisionAvailable)
            {
                var fetchUri = ProviderEndpoints.RepositoryFetchUri(identity, repositoryFullName);
                if (!await git.FetchRevisionAsync(directory, fetchUri, revision, identity.Provider, token, cancellationToken)
                        .ConfigureAwait(false))
                {
                    return new(branch, revision, new Dictionary<string, string>(), "The target revision could not be fetched.");
                }

                setup = await InspectTaskSetupAsync(directory, registration, branch, revision, cancellationToken).ConfigureAwait(false);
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

    private static void SelectedSources(IssueObservation observation, IReadOnlyList<TaskIssueSelection> selection,
        TaskDispatchSources? dispatchSources = null)
    {
        if (observation.State != IssueSyncState.Fresh)
        {
            throw new InvalidOperationException("Refresh the native Issues before preparing Tasks.");
        }

        SelectSources(observation.Issues, selection, dispatchSources);
    }

    private static ObservedIssue[] SelectSources(IReadOnlyList<ObservedIssue> issues, IReadOnlyList<TaskIssueSelection> selection,
        TaskDispatchSources? dispatchSources = null)
    {
        return selection.OrderBy(item => item.IssueId).Select(item =>
        {
            var source = issues.SingleOrDefault(issue => issue.Issue.Id == item.IssueId)
                ?? throw new InvalidOperationException($"Issue ID {item.IssueId} is unavailable. Refresh Issues and check access.");
            if (!source.Issue.IsOpen)
            {
                throw new TaskSourceChangedException($"Issue #{source.Issue.Number} is closed. Select an open Issue.");
            }

            if (source.Revision == item.Revision && dispatchSources is null)
            {
                return source;
            }

            // Keep the prepared identity for discussion verification. Never update persisted evidence here.
            if (dispatchSources?.Match(item, source) is { } previous)
            {
                return previous;
            }

            throw new TaskSourceChangedException($"Issue #{source.Issue.Number} changed. Refresh and select the updated Issue.");
        }).ToArray();
    }

    private static string Fingerprint(string token)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }

    private sealed record AccountVerificationKey(Guid ConnectionId, Guid CredentialId, string Fingerprint);
}