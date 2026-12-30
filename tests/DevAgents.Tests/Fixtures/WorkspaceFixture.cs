// -----------------------------------------------------------------------
// <copyright file="WorkspaceFixture.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Connections;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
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

    internal static TaskOverview CreatePreviewTask(int id, string title)
    {
        return new(new(-id, [new(1, "development", title, "Deliver", "Context", [], [], [], "main", "commit", [], [], "Delivery"),]),
            PreparedTaskStatus.Ready, null, IsSample: true);
    }

    internal static FileLockOptions FastFileLockOptions { get; } = new()
    {
        LockTimeout = TimeSpan.FromMilliseconds(400),
        LockRetryDelay = TimeSpan.FromMilliseconds(10),
        ProjectStoreRetryDelay = TimeSpan.FromMilliseconds(10),
    };

    public WorkspaceFixture(RepositoryPlatform remotePlatform, ILogger<WorkspaceService>? logger = null,
        TaskPreviewStore? taskPreviews = null)
    {
        RemotePlatform = remotePlatform;
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Checkout);
        Relinks = new(Path.Combine(Root, "application", "relinks"), FastFileLockOptions);
        CatalogStore = new(CatalogPath);
        Store = new(this, Relinks);
        GitLabProvider = new(RepositoryPlatform.GitLab, this);
        Service = new(Store, this, [this, GitLabProvider,], this, this, logger ?? NullLogger<WorkspaceService>.Instance, CatalogStore,
            githubDeviceAuth: this, fileLockOptions: Microsoft.Extensions.Options.Options.Create(FastFileLockOptions),
            taskPreviews: taskPreviews, setupStore: new RepositoryLocalProjectSetupStore());
    }

    /// <inheritdoc/>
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

    /// <inheritdoc/>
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

    public IReadOnlyList<NativePullRequest> PullRequests { get; set; } = [];

    public ProviderReadException? Failure { get; set; }

    public ProviderReadException? PullRequestFailure { get; set; }

    public string? UnavailableBranch { get; set; }

    public string? TargetRevisionOverride { get; set; }

    public string? TargetRevisionAfterFetch { get; set; }

    public string? GuidanceTextOverride { get; set; }

    public bool GuidanceRevisionAvailable { get; set; } = true;

    public IReadOnlyList<string> SetupBranches { get; set; } = ["main",];

    public IReadOnlyDictionary<string, IReadOnlyList<string>>? SetupTreePathsByBranch { get; set; }

    public TaskCompletionSource? SetupBranchInspectGate { get; set; }

    public TaskCompletionSource SetupBranchInspectStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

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

    /// <inheritdoc/>
    public Task<HostCredential> SignInAsync(IProgress<GitHubDeviceSignInChallenge> challenge, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DeviceSignInCalls++;
        return Task.FromResult(DeviceCredential ?? new(DeviceSignInToken, false));
    }

    /// <inheritdoc/>
    public Task<HostCredential?> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CredentialRefreshCalls++;
        return Task.FromResult(RefreshedCredential);
    }

    public int CreatedRepositories { get; private set; }

    public int ProjectUploads { get; private set; }

    public bool InterruptUpload { get; set; }

    public bool InterruptAfterCommit { get; set; }

    public bool InterruptBranchSetup { get; set; }

    /// <inheritdoc/>
    public Task EnsureDefaultBranchAsync(Uri apiBaseUri, long id, string branch, string token, CancellationToken cancellationToken)
    {
        if (InterruptBranchSetup)
        {
            throw new IOException("Simulated interruption after publication.");
        }

        Repository = Repository with { DefaultBranch = branch, };
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<NativeRepository> CreateRepositoryAsync(Uri apiBaseUri, ProjectLaunchPlan plan, string token,
        CancellationToken cancellationToken)
    {
        CreatedRepositories++;
        RemoteFullName = plan.FullName;
        Repository = Repository with { FullName = plan.FullName, };
        return Task.FromResult(Repository);
    }

    /// <inheritdoc/>
    public async Task InitializeProjectAsync(ProjectLaunchPlan plan, Uri remote, string token, Func<string, Task> saveRevision,
        CancellationToken cancellationToken)
    {
        ProjectUploads++;
        if (InterruptUpload)
        {
            throw new IOException("Simulated push interruption.");
        }

        Directory.CreateDirectory(plan.Checkout);
        EnsureCheckoutMarker(plan.Checkout);
        await saveRevision("approved-revision").ConfigureAwait(false);
        if (!InterruptAfterCommit)
        {
            return;
        }

        throw new IOException("Simulated lost publication acknowledgement.");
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

    /// <inheritdoc/>
    public Task<IAsyncDisposable> ClaimAsync(Guid id, CancellationToken cancellationToken)
    {
        return Task.FromResult<IAsyncDisposable>(new MemoryStream());
    }

    /// <inheritdoc/>
    public Task<IReadOnlyDictionary<string, string>> ReadGuidanceAsync(string checkout, string branch, string revision,
        CancellationToken cancellationToken)
    {
        var text = GuidanceTextOverride ?? "Fixture project intent " + branch;
        var guidance = new Dictionary<string, string>() { ["docs/product/README.md"] = text, };
        return Task.FromResult<IReadOnlyDictionary<string, string>>(guidance);
    }

    /// <inheritdoc/>
    public async Task<HostCredential?> ReadAsync(Guid id, CancellationToken cancellationToken)
    {
        if (CredentialReadGate is { } gate)
        {
            CredentialReadStarted.TrySetResult();
            await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return _tokens.GetValueOrDefault(id);
    }

    /// <inheritdoc/>
    public Task<HostCredential?> ReadLegacyGitHubAsync(Guid id, CancellationToken cancellationToken)
    {
        return Task.FromResult<HostCredential?>(!_tokens.ContainsKey(id) && _legacyGitHubTokens.TryGetValue(id, out var token)
            ? new(token, false) : null);
    }

    /// <inheritdoc/>
    public Task<bool> SaveAsync(Guid id, string token, bool allowSessionOnly, CancellationToken cancellationToken)
    {
        return SaveAsync(id, new HostCredential(token, false), allowSessionOnly, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<bool> SaveAsync(Guid id, HostCredential credential, bool allowSessionOnly, CancellationToken cancellationToken)
    {
        if (RejectCredentialSave)
        {
            throw new HostCredentialUnavailableException();
        }

        _tokens[id] = credential.WithSessionOnly(allowSessionOnly);
        return Task.FromResult(allowSessionOnly);
    }

    /// <inheritdoc/>
    public Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        if (RejectCredentialDelete)
        {
            throw new IOException("Controlled vault cleanup failure.");
        }

        _tokens.Remove(id);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<byte[]?> ReadAccountAvatarAsync(Uri apiBaseUri, NativeAccount account, string token, in CancellationToken cancellationToken)
    {
        return Task.FromResult(AccountAvatar);
    }

    /// <inheritdoc/>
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

    /// <inheritdoc/>
    public Task<NativeRepository> FindRepositoryAsync(Uri apiBaseUri, string fullName, string token, CancellationToken cancellationToken)
    {
        FirstRequestedRepository ??= fullName;
        if (RepositoryLookupFailure is { } failure)
        {
            throw failure;
        }

        return Task.FromResult(RepositoryByName?.Invoke(fullName, token) ?? Repository);
    }

    /// <inheritdoc/>
    public Task<NativeRepository> GetRepositoryAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken)
    {
        if (RepositoryReadFailure is { } failure)
        {
            throw failure;
        }

        return Task.FromResult(RepositoryById?.Invoke(id) ?? Repository);
    }

    /// <inheritdoc/>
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

    /// <inheritdoc/>
    public Task<string> GetTargetRevisionAsync(Uri apiBaseUri, long id, string branch, string token, CancellationToken cancellationToken)
    {
        if (branch == UnavailableBranch)
        {
            throw new ProviderReadException("Controlled missing branch.", false, false);
        }

        return Task.FromResult(TargetRevisionOverride ?? new(branch == "main" ? 'a' : 'b', 40));
    }

    /// <inheritdoc/>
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

    /// <inheritdoc/>
    public Task<IReadOnlyList<NativePullRequest>> ListPullRequestsAsync(Uri apiBaseUri, long id, string token,
        in CancellationToken cancellationToken)
    {
        if (PullRequestFailure is { } failure)
        {
            throw failure;
        }

        return Task.FromResult(PullRequests);
    }

    /// <inheritdoc/>
    public Task<IssueChoices> ListChoicesAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken)
    {
        ChoiceReads++;
        return Task.FromResult(new IssueChoices([new(7, "owner"),], [new(3, "bug", "123456"),], []));
    }

    public IReadOnlyList<NativeIssueComment> IssueComments { get; set; } = [];

    /// <inheritdoc/>
    public Task<IReadOnlyList<NativeIssueComment>> ListIssueCommentsAsync(Uri apiBaseUri, long id, int issueNumber, string token,
        in CancellationToken cancellationToken)
    {
        return Task.FromResult(IssueComments);
    }

    /// <inheritdoc/>
    public Task<string> ResolveWorkspaceRootAsync(string root, CancellationToken cancellationToken)
    {
        return Task.FromResult(WorkspacePaths.Resolve(root, "."));
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<GitCheckout>> PreviewAsync(string root, CancellationToken cancellationToken)
    {
        return new GitCheckoutInspector().PreviewAsync(root, cancellationToken);
    }

    /// <inheritdoc/>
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

    /// <inheritdoc/>
    Task<IReadOnlyList<RecentWorkspace>> IWorkspaceHistoryStore.ReadAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<RecentWorkspace> result = _recent.Select(path => new RecentWorkspace(
            _workspaceNames.GetValueOrDefault(path, Path.GetFileName(path)), path, true)).ToArray();
        return Task.FromResult(result);
    }

    /// <inheritdoc/>
    public Task RememberAsync(string path, CancellationToken cancellationToken)
    {
        _recent.Remove(path);
        _recent.Insert(0, path);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task ForgetAsync(string path, CancellationToken cancellationToken)
    {
        _recent.Remove(path);
        _workspaceNames.Remove(path);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task RenameAsync(string path, string name, CancellationToken cancellationToken)
    {
        if (_recent.Contains(path))
        {
            _workspaceNames[path] = name;
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<IReadOnlyDictionary<string, WorkspaceScopeOverrides>> ReadScopeOverridesAsync(CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, WorkspaceScopeOverrides> values = new Dictionary<string, WorkspaceScopeOverrides>(_scopeOverrides);
        return Task.FromResult(values);
    }

    /// <inheritdoc/>
    public Task SaveScopeOverridesAsync(string key, WorkspaceScopeOverrides settings, CancellationToken cancellationToken)
    {
        _scopeOverrides[key] = settings;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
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

    /// <inheritdoc/>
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

    /// <inheritdoc/>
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

    public IReadOnlyList<string> SetupTreePaths { get; set; } =
    [
        "README.md",
        "docs/product/README.md",
        "docs/principles/README.md",
        "docs/architecture/README.md",
        "docs/development/verification.md",
        "docs/development/commits.md",
        "build/verify.ps1",
    ];

    public IReadOnlyDictionary<string, string> SetupFileContents { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["README.md"] = "# Fixture Repository",
        ["docs/product/README.md"] = "# Product Intent",
        ["docs/principles/README.md"] = "# Engineering Principles",
        ["docs/architecture/README.md"] = "# Architecture",
        ["docs/development/verification.md"] = "# Verification Guide",
        ["docs/development/commits.md"] = "# Commit Guide",
    };

    /// <inheritdoc/>
    public Task<string?> ResolveLocalBranchRevisionAsync(string checkout, string branch, string? remoteName,
        in CancellationToken cancellationToken)
    {
        _ = checkout;
        _ = remoteName;
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<string?>(GuidanceRevisionAvailable && SetupBranches.Contains(branch, StringComparer.Ordinal)
            ? "2222222222222222222222222222222222222222"
            : null);
    }

    public async Task<ProjectSetupObservation> InspectProjectSetupAsync(string checkout, string branch, string revision,
        ProjectSetupConfiguration? savedConfiguration, CancellationToken cancellationToken,
        string? defaultBranch = null, string? remoteName = null, RepositoryPlatform? platform = null)
    {
        if (GuidanceFailure is { } failure)
        {
            throw failure;
        }

        if (SetupBranchInspectGate is { } gate
            && !string.IsNullOrWhiteSpace(defaultBranch)
            && !string.Equals(branch, defaultBranch, StringComparison.Ordinal))
        {
            SetupBranchInspectGate = null;
            SetupBranchInspectStarted.TrySetResult();
            await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        var effectiveDefaultBranch = string.IsNullOrWhiteSpace(defaultBranch) ? branch : defaultBranch;
        var treePaths = SetupTreePathsByBranch is not null
            && SetupTreePathsByBranch.TryGetValue(branch, out var branchPaths)
            ? branchPaths
            : SetupTreePaths;
        var branchSet = new HashSet<string>(SetupBranches, StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(effectiveDefaultBranch))
        {
            branchSet.Add(effectiveDefaultBranch);
        }

        if (savedConfiguration?.BranchOverrides is { Count: > 0, })
        {
            foreach (var key in savedConfiguration.BranchOverrides.Keys)
            {
                if (!string.IsNullOrWhiteSpace(key))
                {
                    branchSet.Add(key);
                }
            }
        }

        var availableBranches = new List<string>(branchSet.Count);
        if (!string.IsNullOrWhiteSpace(effectiveDefaultBranch))
        {
            availableBranches.Add(effectiveDefaultBranch);
            branchSet.Remove(effectiveDefaultBranch);
        }

        availableBranches.AddRange(branchSet.OrderBy(item => item, StringComparer.Ordinal));

        var hasSaved = savedConfiguration is not null;
        var baseConfig = savedConfiguration ?? ProjectContextMapBuilder.DetectDefaults(treePaths, platform);
        var effectiveConfig = baseConfig.ResolveForBranch(branch, effectiveDefaultBranch);
        if (!GuidanceRevisionAvailable)
        {
            var emptyCategories = Enum.GetValues<ProjectContextCategory>()
                .Select(category => new ProjectContextCategoryObservation(category, [], [],
                    ProjectContextMapBuilder.NormalizePrompt(effectiveConfig.PromptFor(category))))
                .ToArray();
            var unavailableMap = ProjectContextMapBuilder.BuildContextMap(branch, revision, false,
                effectiveConfig.VerificationScript, false, emptyCategories, effectiveConfig.VerificationPrompt);
            var unavailableDigest = ProjectContextMapBuilder.ComputeContextDigest(branch, revision, effectiveConfig,
                effectiveConfig.VerificationScript, null, emptyCategories);
            return new ProjectSetupObservation(branch, revision, false, hasSaved, baseConfig,
                effectiveConfig.VerificationScript, false, null, emptyCategories, unavailableMap, unavailableDigest,
                effectiveDefaultBranch, availableBranches);
        }

        var scriptPath = string.IsNullOrWhiteSpace(effectiveConfig.VerificationScript) ? null : effectiveConfig.VerificationScript.Trim();
        var scriptPresent = scriptPath is not null && treePaths.Contains(scriptPath, StringComparer.Ordinal);
        var scriptSha = scriptPresent ? "1111111111111111111111111111111111111111" : null;
        var categories = new List<ProjectContextCategoryObservation>();
        foreach (var category in Enum.GetValues<ProjectContextCategory>())
        {
            var match = GitIgnoreMatcher.Match(treePaths, effectiveConfig.PatternsFor(category));
            var matches = match.MatchedPaths.Select(path =>
            {
                string? content = null;
                if (path == "docs/product/README.md" && GuidanceTextOverride is not null)
                {
                    content = GuidanceTextOverride;
                }
                else if (SetupFileContents.TryGetValue(path, out var text))
                {
                    content = text;
                }

                var title = content is not null
                    ? ProjectContextMapBuilder.ExtractSummary(path, content) : null;
                var sha = content is not null
                    ? Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
                        System.Text.Encoding.UTF8.GetBytes(content)))[..40]
                    : "2222222222222222222222222222222222222222";
                return new ProjectContextMatch(path, sha, title);
            }).ToArray();
            categories.Add(new(category, matches, match.Warnings,
                ProjectContextMapBuilder.NormalizePrompt(effectiveConfig.PromptFor(category))));
        }

        var contextMap = ProjectContextMapBuilder.BuildContextMap(branch, revision, true,
            scriptPath, scriptPresent, categories, effectiveConfig.VerificationPrompt);
        var digest = ProjectContextMapBuilder.ComputeContextDigest(branch, revision, effectiveConfig, scriptPath, scriptSha, categories);
        return new ProjectSetupObservation(branch, revision, true, hasSaved, baseConfig,
            scriptPath, scriptPresent, scriptSha, categories, contextMap, digest,
            effectiveDefaultBranch, availableBranches);
    }

    /// <inheritdoc/>
    public Task<ProjectSetupConfiguration> DetectProjectSetupAsync(string checkout, string revision,
        CancellationToken cancellationToken, RepositoryPlatform? platform = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(ProjectContextMapBuilder.DetectDefaults(SetupTreePaths, platform));
    }

    /// <inheritdoc/>
    public Task<IReadOnlyDictionary<string, string>> ReadProjectContextFilesAsync(string checkout, string revision,
        IReadOnlyList<string> paths, int maxTotalBytes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            if (SetupFileContents.TryGetValue(path, out var content))
            {
                result[path] = content;
            }
        }

        return Task.FromResult<IReadOnlyDictionary<string, string>>(result);
    }

    /// <inheritdoc/>
    public Task<bool> FetchRevisionAsync(string checkout, Uri repository, string revision, RepositoryPlatform provider, string token,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        FetchedRevision = revision;
        FetchedRepository = repository;
        if (FetchRevisionSucceeds)
        {
            GuidanceRevisionAvailable = true;
            TargetRevisionOverride = TargetRevisionAfterFetch ?? TargetRevisionOverride;
        }

        return Task.FromResult(FetchRevisionSucceeds);
    }

    public List<string> PlanningRevisions { get; } = [];

    /// <inheritdoc/>
    public Task<PlanningCheckout> OpenPlanningCheckoutAsync(string checkout, string revision, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        PlanningRevisions.Add(revision);
        return Task.FromResult(new PlanningCheckout(checkout, () => ValueTask.CompletedTask));
    }

    /// <inheritdoc/>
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
        /// <inheritdoc/>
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

        public IReadOnlyList<NativePullRequest> PullRequests { get; set; } = [];

        public ProviderReadException? RepositoryLookupFailure { get; set; }

        public Uri? LastApiBaseUri { get; private set; }

        public string? LastRequestedRepository { get; private set; }

        /// <inheritdoc/>
        public Task<NativeAccount> VerifyAccountAsync(Uri apiBaseUri, string token, CancellationToken cancellationToken)
        {
            LastApiBaseUri = apiBaseUri;
            return Task.FromResult(new NativeAccount(AccountId, AccountLogin));
        }

        /// <inheritdoc/>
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

        /// <inheritdoc/>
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

        /// <inheritdoc/>
        public Task<byte[]?> ReadAvatarAsync(Uri apiBaseUri, NativeRepository repository, string token,
            in CancellationToken cancellationToken)
        {
            return Task.FromResult(Avatar);
        }

        /// <inheritdoc/>
        public Task<byte[]?> ReadGroupAvatarAsync(Uri apiBaseUri, string groupPath, string token, in CancellationToken cancellationToken)
        {
            return Task.FromResult(GroupAvatars.GetValueOrDefault(groupPath));
        }

        /// <inheritdoc/>
        public Task<string> GetTargetRevisionAsync(Uri apiBaseUri, long id, string branch, string token,
            CancellationToken cancellationToken)
        {
            LastApiBaseUri = apiBaseUri;
            return Task.FromResult(new string('c', 40));
        }

        /// <inheritdoc/>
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

        /// <inheritdoc/>
        public Task<IReadOnlyList<NativeIssueComment>> ListIssueCommentsAsync(Uri apiBaseUri, long id, int issueNumber, string token,
            in CancellationToken cancellationToken)
        {
            return Task.FromResult(owner.IssueComments);
        }

        /// <inheritdoc/>
        public Task<IssueChoices> ListChoicesAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken)
        {
            LastApiBaseUri = apiBaseUri;
            return Task.FromResult(Choices);
        }

        /// <inheritdoc/>
        public Task<IReadOnlyList<NativePullRequest>> ListPullRequestsAsync(Uri apiBaseUri, long id, string token,
            in CancellationToken cancellationToken)
        {
            LastApiBaseUri = apiBaseUri;
            return Task.FromResult(PullRequests);
        }
    }
}