// -----------------------------------------------------------------------
// <copyright file="WorkspaceFixture.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Connections;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;
using DevAgents.Application.Tasks;
using DevAgents.Application.Workspaces;
using DevAgents.Infrastructure.Connections;
using DevAgents.Infrastructure.Workspaces;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DevAgents.Tests;

internal sealed class WorkspaceFixture : IHostCredentialStore, IProjectProvider, IGitCheckoutInspector,
    IWorkspaceHistoryStore, IGitHubDeviceAuthClient, IDisposable
{
    private readonly Dictionary<Guid, HostCredential> _tokens = [];

    private readonly Dictionary<Guid, string> _legacyGitHubTokens = [];

    private readonly List<string> _recent = [];

    private readonly Dictionary<string, string> _workspaceNames = new(StringComparer.Ordinal);

    private readonly Dictionary<string, WorkspaceScopeOverrides> _scopeOverrides = new(StringComparer.Ordinal);

    private int _accountVerificationReads;

    public WorkspaceFixture(ILogger<WorkspaceService>? logger = null, TaskPreviewStore? taskPreviews = null)
        : this(RepositoryPlatform.GitHub, logger, taskPreviews)
    {
    }

    public WorkspaceFixture(RepositoryPlatform remotePlatform, ILogger<WorkspaceService>? logger = null,
        TaskPreviewStore? taskPreviews = null)
    {
        RemotePlatform = remotePlatform;
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Checkout);
        Relinks = new(Path.Combine(Root, "application", "relinks"));
        CatalogStore = new(CatalogPath);
        Store = new(this, Relinks);
        GitLabProvider = new(RepositoryPlatform.GitLab, this);
        Service = new(Store, this, [this, GitLabProvider,], this, this, logger ?? NullLogger<WorkspaceService>.Instance, CatalogStore,
            githubDeviceAuth: this, taskPreviews: taskPreviews);
    }

    public RepositoryPlatform Platform
    {
        get
        {
            return RepositoryPlatform.GitHub;
        }
    }

    public RepositoryPlatform RemotePlatform { get; set; }

    public FakeProjectProvider GitLabProvider { get; }

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "devagents-test-" + Guid.NewGuid().ToString("N"));

    public string Checkout
    {
        get
        {
            return Path.Combine(Root, "repo");
        }
    }

    public WorkspaceService Service { get; }

    public WorkspaceManifestStore Store { get; }

    public ProjectRelinkReceiptStore Relinks { get; }

    public string CatalogPath
    {
        get
        {
            return Path.Combine(Root, "application", "connections.json");
        }
    }

    public ConnectionCatalogStore CatalogStore { get; }

    public bool DiscoverCheckout { get; set; }

    public IReadOnlyList<GitCheckout>? DiscoveredCheckouts { get; set; }

    public string RemoteFullName { get; set; } = "owner/repo";

    public GitRemote? AlternateRemote { get; set; }

    public ProviderReadException? RepositoryLookupFailure { get; set; }

    public ProviderReadException? RepositoryReadFailure { get; set; }

    public ProviderReadException? AccountVerificationFailure { get; set; }

    public string? RejectedAccountToken { get; set; }

    public InvalidOperationException? GuidanceFailure { get; set; }

    public string? FirstRequestedRepository { get; private set; }

    public long AccountId { get; set; } = 7;

    public string? AccountNickname { get; set; }

    public byte[]? AccountAvatar { get; set; }

    public byte[]? RepositoryAvatar { get; set; }

    public TaskCompletionSource? RepositoryAvatarGate { get; set; }

    public bool IsConfigured { get; } = true;

    public string DeviceSignInToken { get; set; } = "fixture-token";

    public HostCredential? DeviceCredential { get; set; }

    public HostCredential? RefreshedCredential { get; set; }

    public int CredentialRefreshCalls { get; private set; }

    public int DeviceSignInCalls { get; private set; }

    public NativeRepository Repository { get; set; } = new(42, 3, "owner/repo", "main", true);

    public Func<long, NativeRepository>? RepositoryById { get; set; }

    public Func<string, string, NativeRepository>? RepositoryByName { get; set; }

    public IReadOnlyList<NativeIssue> Issues { get; set; } =
        [new(91, 1, "Work", "Description", new Uri("https://github.com/owner/repo/issues/1"), "open", null, [new(7, "owner"),],
            [new(3, "bug", "123456"),], null, DateTimeOffset.UnixEpoch),];

    public ProviderReadException? Failure { get; set; }

    public string? UnavailableBranch { get; set; }

    public string? TargetRevisionOverride { get; set; }

    public string? GuidanceTextOverride { get; set; }

    public bool GuidanceRevisionAvailable { get; set; } = true;

    public bool FetchRevisionSucceeds { get; set; }

    public string? FetchedRevision { get; private set; }

    public Uri? FetchedRepository { get; private set; }

    public TaskCompletionSource? DiscoveryGate { get; set; }

    public TaskCompletionSource DiscoveryStarted { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource? IssueGate { get; set; }

    public TaskCompletionSource IssueStarted { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int Reads { get; private set; }

    public int ChoiceReads { get; private set; }

    public int AccountVerificationReads
    {
        get
        {
            return Volatile.Read(ref _accountVerificationReads);
        }
    }

    public bool RejectCredentialSave { get; set; }

    public bool RejectCredentialDelete { get; set; }

    public TaskCompletionSource? CredentialReadGate { get; set; }

    public TaskCompletionSource CredentialReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int CredentialCount
    {
        get
        {
            return _tokens.Count;
        }
    }

    public void EndCredentialSessions()
    {
        foreach (var id in _tokens.Where(item => item.Value.SessionOnly).Select(item => item.Key).ToArray())
        {
            _tokens.Remove(id);
        }
    }

    public void StoreLegacyGitHubToken(in Guid id, string token)
    {
        _legacyGitHubTokens[id] = token;
    }

    public Task<HostCredential> SignInAsync(IProgress<GitHubDeviceSignInChallenge> challenge, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DeviceSignInCalls++;
        return Task.FromResult(DeviceCredential ?? new(DeviceSignInToken, false));
    }

    public Task<HostCredential?> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CredentialRefreshCalls++;
        return Task.FromResult(RefreshedCredential);
    }

    public async Task<RepositoryIdentity> RegisterAsync()
    {
        await Service.OpenAsync(Root, CancellationToken.None).ConfigureAwait(false);
        await Service.ConnectAsync("test-token", true, null, CancellationToken.None).ConfigureAwait(false);
        return await Service.RegisterAsync(Checkout, "origin", Service.State.Connections[0].Connection.Id, false, CancellationToken.None)
            .ConfigureAwait(false);
    }

    public async Task<string> WriteLegacyManifestAsync(WorkspaceManifest manifest, CancellationToken cancellationToken)
    {
        foreach (var project in manifest.Projects)
        {
            await InspectAsync(Root, WorkspacePaths.Resolve(Root, project.CheckoutPath), cancellationToken).ConfigureAwait(false);
        }

        var path = Path.Combine(Root, "devagents.workspace.json");
        var json = System.Text.Json.JsonSerializer.Serialize(manifest, RepositoryLocalProjectStore.Json);
        await File.WriteAllTextAsync(path, json, cancellationToken).ConfigureAwait(false);
        return path;
    }

    public Task<IAsyncDisposable> ClaimAsync(Guid id, CancellationToken cancellationToken)
    {
        return Task.FromResult<IAsyncDisposable>(new MemoryStream());
    }

    public Task<IReadOnlyDictionary<string, string>> ReadGuidanceAsync(string checkout, string branch, string revision,
        CancellationToken cancellationToken)
    {
        var text = GuidanceTextOverride ?? "Fixture project intent " + branch;
        var guidance = new Dictionary<string, string>() { ["docs/product/README.md"] = text, };
        return Task.FromResult<IReadOnlyDictionary<string, string>>(guidance);
    }

    public async Task<HostCredential?> ReadAsync(Guid id, CancellationToken cancellationToken)
    {
        if (CredentialReadGate is { } gate)
        {
            CredentialReadStarted.TrySetResult();
            await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return _tokens.GetValueOrDefault(id);
    }

    public Task<HostCredential?> ReadLegacyGitHubAsync(Guid id, CancellationToken cancellationToken)
    {
        return Task.FromResult<HostCredential?>(!_tokens.ContainsKey(id) && _legacyGitHubTokens.TryGetValue(id, out var token)
            ? new(token, false) : null);
    }

    public Task<bool> SaveAsync(Guid id, string token, bool allowSessionOnly, CancellationToken cancellationToken)
    {
        return SaveAsync(id, new HostCredential(token, false), allowSessionOnly, cancellationToken);
    }

    public Task<bool> SaveAsync(Guid id, HostCredential credential, bool allowSessionOnly, CancellationToken cancellationToken)
    {
        if (RejectCredentialSave)
        {
            throw new HostCredentialUnavailableException();
        }

        _tokens[id] = credential.WithSessionOnly(allowSessionOnly);
        return Task.FromResult(allowSessionOnly);
    }

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        if (RejectCredentialDelete)
        {
            throw new IOException("Controlled vault cleanup failure.");
        }

        _tokens.Remove(id);
        return Task.CompletedTask;
    }

    public Task<byte[]?> ReadAccountAvatarAsync(Uri apiBaseUri, NativeAccount account, string token, in CancellationToken cancellationToken)
    {
        return Task.FromResult(AccountAvatar);
    }

    public Task<NativeAccount> VerifyAccountAsync(Uri apiBaseUri, string token, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _accountVerificationReads);
        if (AccountVerificationFailure is { } failure)
        {
            throw failure;
        }

        if (token == RejectedAccountToken)
        {
            throw new ProviderReadException("Controlled GitHub authorization rejected (HTTP 401).", true, false);
        }

        return Task.FromResult(new NativeAccount(AccountId, "owner") { DisplayName = AccountNickname, });
    }

    public Task<NativeRepository> FindRepositoryAsync(Uri apiBaseUri, string fullName, string token, CancellationToken cancellationToken)
    {
        FirstRequestedRepository ??= fullName;
        if (RepositoryLookupFailure is { } failure)
        {
            throw failure;
        }

        return Task.FromResult(RepositoryByName?.Invoke(fullName, token) ?? Repository);
    }

    public Task<NativeRepository> GetRepositoryAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken)
    {
        if (RepositoryReadFailure is { } failure)
        {
            throw failure;
        }

        return Task.FromResult(RepositoryById?.Invoke(id) ?? Repository);
    }

    public Task<byte[]?> ReadAvatarAsync(Uri apiBaseUri, NativeRepository repository, string token, in CancellationToken cancellationToken)
    {
        return RepositoryAvatarGate is { } gate
            ? ReadRepositoryAvatarAsync(gate, cancellationToken) : Task.FromResult(RepositoryAvatar);
    }

    private async Task<byte[]?> ReadRepositoryAvatarAsync(TaskCompletionSource gate, CancellationToken cancellationToken)
    {
        await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        return RepositoryAvatar;
    }

    public Task<string> GetTargetRevisionAsync(Uri apiBaseUri, long id, string branch, string token, CancellationToken cancellationToken)
    {
        if (branch == UnavailableBranch)
        {
            throw new ProviderReadException("Controlled missing branch.", false, false);
        }

        return Task.FromResult(TargetRevisionOverride ?? new(branch == "main" ? 'a' : 'b', 40));
    }

    public async Task<IReadOnlyList<NativeIssue>> ListIssuesAsync(Uri apiBaseUri, long id, string token,
        CancellationToken cancellationToken)
    {
        Reads++;
        var gate = IssueGate;
        var issues = Issues;
        IssueStarted.TrySetResult();
        if (gate is not null)
        {
            await gate.Task.ConfigureAwait(false);
        }

        if (Failure is { } failure)
        {
            throw failure;
        }

        return issues;
    }

    public Task<IssueChoices> ListChoicesAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken)
    {
        ChoiceReads++;
        return Task.FromResult(new IssueChoices([new(7, "owner"),], [new(3, "bug", "123456"),], []));
    }

    public IReadOnlyList<NativeIssueComment> IssueComments { get; set; } = [];

    public Task<IReadOnlyList<NativeIssueComment>> ListIssueCommentsAsync(Uri apiBaseUri, long id, int issueNumber, string token,
        in CancellationToken cancellationToken)
    {
        return Task.FromResult(IssueComments);
    }

    public Task<string> ResolveWorkspaceRootAsync(string root, CancellationToken cancellationToken)
    {
        return Task.FromResult(WorkspacePaths.Resolve(root, "."));
    }

    public Task<IReadOnlyList<GitCheckout>> PreviewAsync(string root, CancellationToken cancellationToken)
    {
        return new GitCheckoutInspector().PreviewAsync(root, cancellationToken);
    }

    public async Task<IReadOnlyList<GitCheckout>> DiscoverAsync(string root, CancellationToken cancellationToken)
    {
        DiscoveryStarted.TrySetResult();
        if (DiscoveryGate is { } gate)
        {
            await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        var simulated = WorkspacePaths.Resolve(root, ".") == WorkspacePaths.Resolve(Root, ".")
            ? DiscoveredCheckouts ?? (DiscoverCheckout ? [new("repo", Remotes()),] : []) : [];
        foreach (var checkout in simulated)
        {
            await InspectAsync(root, WorkspacePaths.Resolve(root, checkout.RelativePath), cancellationToken).ConfigureAwait(false);
        }

        var actual = await new GitCheckoutInspector().DiscoverAsync(root, cancellationToken).ConfigureAwait(false);
        return simulated.Concat(actual.Where(checkout => simulated.All(item => item.RelativePath != checkout.RelativePath))).ToArray();
    }

    Task<IReadOnlyList<RecentWorkspace>> IWorkspaceHistoryStore.ReadAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<RecentWorkspace> result = _recent.Select(path => new RecentWorkspace(
            _workspaceNames.GetValueOrDefault(path, Path.GetFileName(path)), path, true)).ToArray();
        return Task.FromResult(result);
    }

    public Task RememberAsync(string path, CancellationToken cancellationToken)
    {
        _recent.Remove(path);
        _recent.Insert(0, path);
        return Task.CompletedTask;
    }

    public Task ForgetAsync(string path, CancellationToken cancellationToken)
    {
        _recent.Remove(path);
        _workspaceNames.Remove(path);
        return Task.CompletedTask;
    }

    public Task RenameAsync(string path, string name, CancellationToken cancellationToken)
    {
        if (_recent.Contains(path))
        {
            _workspaceNames[path] = name;
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyDictionary<string, WorkspaceScopeOverrides>> ReadScopeOverridesAsync(CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, WorkspaceScopeOverrides> values = new Dictionary<string, WorkspaceScopeOverrides>(_scopeOverrides);
        return Task.FromResult(values);
    }

    public Task SaveScopeOverridesAsync(string key, WorkspaceScopeOverrides settings, CancellationToken cancellationToken)
    {
        _scopeOverrides[key] = settings;
        return Task.CompletedTask;
    }

    public Task<GitCheckout> InspectAsync(string root, string checkout, CancellationToken cancellationToken)
    {
        EnsureCheckoutMarker(checkout);
        var relative = WorkspacePaths.GetRelative(root, checkout);
        if (DiscoveredCheckouts?.FirstOrDefault(item => item.RelativePath == relative) is { } matched)
        {
            return Task.FromResult(matched);
        }

        return Task.FromResult(new GitCheckout(relative, Remotes()));
    }

    private static void EnsureCheckoutMarker(string checkout)
    {
        var marker = Path.Combine(checkout, ".git");
        if (Directory.Exists(marker) || File.Exists(marker))
        {
            return;
        }

        Directory.CreateDirectory(marker);
        Directory.CreateDirectory(Path.Combine(marker, "objects"));
        Directory.CreateDirectory(Path.Combine(marker, "refs", "heads"));
        Directory.CreateDirectory(Path.Combine(marker, "refs", "tags"));
        File.WriteAllText(Path.Combine(marker, "HEAD"), "ref: refs/heads/main\n");
        File.WriteAllText(Path.Combine(marker, "config"), "[core]\n repositoryformatversion = 0\n bare = false\n");
    }

    public string? RemoteAddress { get; set; }

    private IReadOnlyList<GitRemote> Remotes()
    {
        return AlternateRemote is { } alternate
            ? [new("origin", RemoteFullName, RemotePlatform, RemoteAddress), alternate,]
            : [new("origin", RemoteFullName, RemotePlatform, RemoteAddress),];
    }

    public Task<GitCheckout> ConfigureRemoteAsync(string root, string checkout, RepositoryPlatform provider, string address,
        CancellationToken cancellationToken)
    {
        var relative = WorkspacePaths.GetRelative(root, checkout);
        var updated = new GitCheckout(relative, [new("origin", RemoteFullName, provider, address),]);
        if (DiscoveredCheckouts is not null)
        {
            DiscoveredCheckouts = DiscoveredCheckouts
                .Select(item => item.RelativePath == relative ? updated : item)
                .ToArray();
        }

        return Task.FromResult(updated);
    }

    public Task<GuidanceObservation> InspectGuidanceAsync(string checkout, string branch, string revision,
        CancellationToken cancellationToken)
    {
        if (GuidanceFailure is { } failure)
        {
            throw failure;
        }

        return Task.FromResult(new GuidanceObservation(branch, revision, GuidanceRevisionAvailable,
            GuidanceRevisionAvailable ? [new("docs/product/README.md", true),] : []));
    }

    public Task<bool> FetchRevisionAsync(string checkout, Uri repository, string revision, RepositoryPlatform provider, string token,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        FetchedRevision = revision;
        FetchedRepository = repository;
        if (FetchRevisionSucceeds)
        {
            GuidanceRevisionAvailable = true;
        }

        return Task.FromResult(FetchRevisionSucceeds);
    }

    public List<string> PlanningRevisions { get; } = [];

    public Task<PlanningCheckout> OpenPlanningCheckoutAsync(string checkout, string revision, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        PlanningRevisions.Add(revision);
        return Task.FromResult(new PlanningCheckout(checkout, () => ValueTask.CompletedTask));
    }

    public void Dispose()
    {
        Service.Dispose();
        foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
        }

        Directory.Delete(Root, true);
    }

    internal sealed class FakeProjectProvider(RepositoryPlatform platform, WorkspaceFixture owner) : IProjectProvider
    {
        public RepositoryPlatform Platform { get; } = platform;

        public long AccountId { get; set; } = 107;

        public string AccountLogin { get; set; } = "gitlab-user";

        public NativeRepository Repository { get; set; } = new(142, 103, "group/sub/repo", "main", true);

        public Func<long, NativeRepository>? RepositoryById { get; set; }

        public Func<long, IReadOnlyList<NativeIssue>>? IssuesByRepository { get; set; }

        public Func<long, Task>? IssueGateByRepository { get; set; }

        public byte[]? Avatar { get; set; }

        public Dictionary<string, byte[]> GroupAvatars { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string? DeniedRepositoryToken { get; set; }

        public TaskCompletionSource DeniedRepositoryRead { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<NativeIssue> Issues { get; set; } =
        [
            new(901, 1, "GitLab Work", "Details", new Uri("https://gitlab.com/group/sub/repo/-/issues/1"), "open", null,
                [new(107, "gitlab-user"),], [new(30, "bug", "ff0000"),], new NativeMilestone(50, 2, "Sprint 1", "open"),
                DateTimeOffset.UnixEpoch),
        ];

        public IssueChoices Choices { get; set; } = new(
            [new(107, "gitlab-user"),],
            [new(30, "bug", "ff0000"),],
            [new(50, 2, "Sprint 1", "open"),]);

        public ProviderReadException? RepositoryLookupFailure { get; set; }

        public Uri? LastApiBaseUri { get; private set; }

        public string? LastRequestedRepository { get; private set; }

        public Task<NativeAccount> VerifyAccountAsync(Uri apiBaseUri, string token, CancellationToken cancellationToken)
        {
            LastApiBaseUri = apiBaseUri;
            return Task.FromResult(new NativeAccount(AccountId, AccountLogin));
        }

        public Task<NativeRepository> FindRepositoryAsync(Uri apiBaseUri, string fullName, string token,
            CancellationToken cancellationToken)
        {
            LastApiBaseUri = apiBaseUri;
            LastRequestedRepository = fullName;
            if (RepositoryLookupFailure is { } failure)
            {
                throw failure;
            }

            return Task.FromResult(Repository);
        }

        public Task<NativeRepository> GetRepositoryAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken)
        {
            LastApiBaseUri = apiBaseUri;
            if (token == DeniedRepositoryToken)
            {
                DeniedRepositoryRead.TrySetResult();
                throw new ProviderReadException("Repository is not accessible through this scope.", false, false);
            }

            return Task.FromResult(RepositoryById?.Invoke(id) ?? Repository);
        }

        public Task<byte[]?> ReadAvatarAsync(Uri apiBaseUri, NativeRepository repository, string token,
            in CancellationToken cancellationToken)
        {
            return Task.FromResult(Avatar);
        }

        public Task<byte[]?> ReadGroupAvatarAsync(Uri apiBaseUri, string groupPath, string token, in CancellationToken cancellationToken)
        {
            return Task.FromResult(GroupAvatars.GetValueOrDefault(groupPath));
        }

        public Task<string> GetTargetRevisionAsync(Uri apiBaseUri, long id, string branch, string token,
            CancellationToken cancellationToken)
        {
            LastApiBaseUri = apiBaseUri;
            return Task.FromResult(new string('c', 40));
        }

        public async Task<IReadOnlyList<NativeIssue>> ListIssuesAsync(Uri apiBaseUri, long id, string token,
            CancellationToken cancellationToken)
        {
            LastApiBaseUri = apiBaseUri;
            owner.Reads++;
            if (IssueGateByRepository?.Invoke(id) is { } gate)
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return IssuesByRepository?.Invoke(id) ?? Issues;
        }

        public Task<IReadOnlyList<NativeIssueComment>> ListIssueCommentsAsync(Uri apiBaseUri, long id, int issueNumber, string token,
            in CancellationToken cancellationToken)
        {
            return Task.FromResult(owner.IssueComments);
        }

        public Task<IssueChoices> ListChoicesAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken)
        {
            LastApiBaseUri = apiBaseUri;
            return Task.FromResult(Choices);
        }
    }
}