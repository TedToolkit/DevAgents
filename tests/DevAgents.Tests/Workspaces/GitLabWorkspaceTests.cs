// -----------------------------------------------------------------------
// <copyright file="GitLabWorkspaceTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;
using DevAgents.Application.Workspaces;
using DevAgents.Infrastructure.Workspaces;

using Microsoft.Extensions.Logging.Abstractions;

namespace DevAgents.Tests;

internal sealed class GitLabWorkspaceTests
{
    [Test]
    public async Task ConnectsGitLabComAndIntranetInstancesAndPersistsApplicationCatalogAsync()
    {
        using var fixture = new WorkspaceFixture(RepositoryPlatform.GitLab);
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);

        await fixture.Service.ConnectAsync("glpat-public", true, null, CancellationToken.None, null,
            RepositoryPlatform.GitLab, "https://gitlab.com").ConfigureAwait(false);
        await fixture.Service.ConnectAsync("glpat-intranet", true, null, CancellationToken.None, null,
            RepositoryPlatform.GitLab, "http://192.168.1.10:8080/gitlab").ConfigureAwait(false);

        await Assert.That(fixture.Service.State.Connections.Count).IsEqualTo(2);
        await Assert.That(fixture.Service.State.Connections.All(item => item.Connection.Provider == RepositoryPlatform.GitLab)).IsTrue();
        await Assert.That(fixture.Service.State.Connections.Select(item => item.Connection.ApiBaseUri)).IsEquivalentTo(
            new[] { new Uri("https://gitlab.com/api/v4/"), new Uri("http://192.168.1.10:8080/gitlab/api/v4/"), });

        var catalog = await File.ReadAllTextAsync(fixture.CatalogPath).ConfigureAwait(false);
        await Assert.That(catalog.Contains("glpat-public", StringComparison.Ordinal)).IsFalse();
        await Assert.That(catalog.Contains("glpat-intranet", StringComparison.Ordinal)).IsFalse();
        var reopened = await fixture.Store.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(reopened.Manifest.Connections).IsNull();
        await Assert.That(File.Exists(Path.Combine(fixture.Root, "devagents.workspace.json"))).IsFalse();
        var persistedCatalog = await fixture.CatalogStore.ReadAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(persistedCatalog.Connections.Length).IsEqualTo(2);
        await Assert.That(persistedCatalog.Connections.All(item => item.Provider == RepositoryPlatform.GitLab)).IsTrue();
        await Assert.That(persistedCatalog.Connections.Select(item => item.ApiBaseUri)).IsEquivalentTo(
            new[] { new Uri("https://gitlab.com/api/v4/"), new Uri("http://192.168.1.10:8080/gitlab/api/v4/"), });
    }

    [Test]
    public async Task AutoAttachesDiscoveredGitLabComAndIntranetSubpathCheckoutsAsync()
    {
        using var fixture = new WorkspaceFixture(RepositoryPlatform.GitLab)
        {
            DiscoverCheckout = true,
            RemoteFullName = "gitlab/group/sub/repo",
            RemoteAddress = "http://192.168.1.10:8080/gitlab/group/sub/repo.git",
        };
        fixture.DiscoveredCheckouts =
        [
            new("repo", [new("origin", "gitlab/group/sub/repo", null, "http://192.168.1.10:8080/gitlab/group/sub/repo.git"),]),
        ];

        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.ConnectAsync("glpat-intranet", true, null, CancellationToken.None, null,
            RepositoryPlatform.GitLab, "http://192.168.1.10:8080/gitlab").ConfigureAwait(false);

        await Assert.That(fixture.GitLabProvider.LastRequestedRepository).IsEqualTo("group/sub/repo");
        await Assert.That(fixture.Service.State.Projects.Count).IsEqualTo(1);
        var project = fixture.Service.State.Projects[0];
        await Assert.That(project.Registration.Identity.Provider).IsEqualTo(RepositoryPlatform.GitLab);
        await Assert.That(project.Registration.Identity.ApiBaseUri)
            .IsEqualTo(new Uri("http://192.168.1.10:8080/gitlab/api/v4/"));
        await Assert.That(project.Issues.State).IsEqualTo(IssueSyncState.Fresh);
        await Assert.That(project.Issues.Issues.Single().IsCandidate).IsTrue();
    }

    [Test]
    public async Task ExplicitSelectionLinksSubpathGitLabCheckoutAndEvaluatesIntakeAsync()
    {
        using var fixture = new WorkspaceFixture(RepositoryPlatform.GitLab)
        {
            DiscoverCheckout = true,
            RemoteFullName = "gitlab/group/sub/repo",
            RemoteAddress = "http://192.168.1.10:8080/gitlab/group/sub/repo.git",
        };
        fixture.DiscoveredCheckouts =
        [
            new("repo", [new("origin", "gitlab/group/sub/repo", null, "http://192.168.1.10:8080/gitlab/group/sub/repo.git"),]),
        ];

        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        var selection = new WorkspaceRemoteSelection(fixture.Service.State.Root!, "repo", "origin", "gitlab/group/sub/repo");
        await fixture.Service.ConnectAsync("glpat-intranet", true, null, CancellationToken.None, selection,
            RepositoryPlatform.GitLab, "http://192.168.1.10:8080/gitlab").ConfigureAwait(false);
        await fixture.Service.RefreshDueAsync(CancellationToken.None).ConfigureAwait(false);

        await Assert.That(fixture.GitLabProvider.LastRequestedRepository).IsEqualTo("group/sub/repo");
        await Assert.That(fixture.Service.State.Projects.Count).IsEqualTo(1);
        await Assert.That(fixture.Service.State.Projects[0].Issues.Issues.Single().IsCandidate).IsTrue();

        var connection = fixture.Service.State.Connections.Single().Connection;
        fixture.GitLabProvider.AccountId = 999;
        await Assert.That(() => fixture.Service.ConnectAsync("wrong-account", true, connection.Id, CancellationToken.None))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task UpdateSettingsRejectsCrossProviderOrCrossServerRebindingAsync()
    {
        using var fixture = new WorkspaceFixture(RepositoryPlatform.GitLab)
        {
            DiscoverCheckout = true,
            RemoteFullName = "group/sub/repo",
            RemoteAddress = "https://gitlab.com/group/sub/repo.git",
        };
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.ConnectAsync("ghp-token", true, null, CancellationToken.None, null,
            RepositoryPlatform.GitHub).ConfigureAwait(false);
        await fixture.Service.ConnectAsync("glpat-public", true, null, CancellationToken.None, null,
            RepositoryPlatform.GitLab, "https://gitlab.com").ConfigureAwait(false);
        await fixture.Service.ConnectAsync("glpat-intranet", true, null, CancellationToken.None, null,
            RepositoryPlatform.GitLab, "http://192.168.1.10:8080/").ConfigureAwait(false);

        var githubConnection = fixture.Service.State.Connections
            .First(item => item.Connection.Provider == RepositoryPlatform.GitHub).Connection;
        var intranetConnection = fixture.Service.State.Connections
            .First(item => item.Connection.ApiBaseUri == new Uri("http://192.168.1.10:8080/api/v4/")).Connection;
        var registration = fixture.Service.State.Projects.Single().Registration;

        await Assert.That(() => fixture.Service.UpdateSettingsAsync(registration with { ConnectionId = githubConnection.Id, },
            CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => fixture.Service.UpdateSettingsAsync(registration with { ConnectionId = intranetConnection.Id, },
            CancellationToken.None)).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task ConfigureRemoteAutoAttachesMatchingGitLabConnectionAsync()
    {
        using var fixture = new WorkspaceFixture(RepositoryPlatform.GitLab)
        {
            RemoteFullName = "group/sub/repo",
            RemoteAddress = "http://192.168.1.10:8080/group/sub/repo.git",
        };
        fixture.DiscoveredCheckouts = [new("repo", []),];

        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.ConnectAsync("glpat-intranet", true, null, CancellationToken.None, null,
            RepositoryPlatform.GitLab, "http://192.168.1.10:8080").ConfigureAwait(false);
        await Assert.That(fixture.Service.State.Projects.Count).IsEqualTo(0);

        await fixture.Service.ConfigureRemoteAsync(fixture.Service.State.Root!, "repo", RepositoryPlatform.GitLab,
            "http://192.168.1.10:8080/group/sub/repo.git", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.Service.State.Projects.Count).IsEqualTo(1);
        await Assert.That(fixture.Service.State.Projects[0].Registration.Identity.Provider).IsEqualTo(RepositoryPlatform.GitLab);
    }

    [Test]
    public async Task OpeningWorkspacePublishesEachCheckoutBeforeDiscoveryCompletesAsync()
    {
        using var fixture = new WorkspaceFixture(RepositoryPlatform.GitLab);
        var delayed = new DelayedDiscoveryInspector();
        var first = Path.Combine(fixture.Root, "first");
        var second = Path.Combine(fixture.Root, "second");
        await fixture.InspectAsync(fixture.Root, first, CancellationToken.None).ConfigureAwait(false);
        await fixture.InspectAsync(fixture.Root, second, CancellationToken.None).ConfigureAwait(false);
        using var service = new WorkspaceService(
            new DevAgents.Infrastructure.Workspaces.WorkspaceManifestStore(delayed, fixture.Relinks),
            fixture, [fixture, fixture.GitLabProvider,], delayed, fixture, NullLogger<WorkspaceService>.Instance, fixture.CatalogStore);

        var openTask = service.OpenAsync(fixture.Root, CancellationToken.None);
        await WaitUntilAsync(() => delayed.DiscoveryCalls == 1).ConfigureAwait(false);
        await Assert.That(service.State.Root).IsEqualTo(WorkspacePaths.Resolve(fixture.Root, "."));
        await Assert.That(service.State.IsDiscovering).IsTrue();
        await Assert.That(service.State.DiscoveredCheckouts).IsEmpty();
        delayed.Report(new("first", []));
        await Assert.That(service.State.DiscoveredCheckouts.Single().RelativePath).IsEqualTo("first");
        await Assert.That(service.State.Manifest).IsNull();
        await Assert.That(openTask.IsCompleted).IsFalse();
        delayed.Report(new("second", []));
        await Assert.That(service.State.DiscoveredCheckouts.Count).IsEqualTo(2);
        delayed.Complete();
        await openTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await Assert.That(service.State.Root).IsNotNull();
        await Assert.That(service.State.IsDiscovering).IsFalse();
        await Assert.That(service.State.DiscoveredCheckouts.Count).IsEqualTo(2);
        await Assert.That(delayed.DiscoveryCalls).IsEqualTo(1);
        await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task CloseCancelsInProgressWorkspaceDiscoveryAsync()
    {
        using var fixture = new WorkspaceFixture(RepositoryPlatform.GitLab);
        var delayed = new DelayedDiscoveryInspector();
        using var service = new WorkspaceService(
            new DevAgents.Infrastructure.Workspaces.WorkspaceManifestStore(delayed, fixture.Relinks),
            fixture, [fixture, fixture.GitLabProvider,], delayed, fixture, NullLogger<WorkspaceService>.Instance, fixture.CatalogStore);

        var opening = service.OpenAsync(fixture.Root, CancellationToken.None);
        await WaitUntilAsync(() => delayed.DiscoveryCalls == 1).ConfigureAwait(false);
        await service.CloseAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await Assert.That(() => opening).Throws<OperationCanceledException>();
        await Assert.That(service.State.Root).IsNull();
        await Assert.That(service.State.IsDiscovering).IsFalse();
    }

    [Test]
    public async Task ExplicitProjectConnectionAutomaticallyAttachesSiblingRepositoriesOnSameServerAsync()
    {
        using var fixture = new WorkspaceFixture(RepositoryPlatform.GitLab);
        var byPath = new Dictionary<string, NativeRepository>(StringComparer.Ordinal)
        {
            ["robimweld/atfield"] = new(690, 886, "robimweld/atfield", "main", true),
            ["robimweld/adam"] = new(654, 870, "robimweld/adam", "development", true),
            ["robimweld/lilith"] = new(650, 870, "robimweld/lilith", "development", true),
        };
        var provider = new MultiRepoFakeProvider(RepositoryPlatform.GitLab, byPath);
        using var service = new WorkspaceService(
            fixture.Store,
            fixture, [fixture, provider,], fixture, fixture, NullLogger<WorkspaceService>.Instance, fixture.CatalogStore);
        fixture.DiscoveredCheckouts =
        [
            new("ATField", [new("origin", "robimweld/atfield", null, "http://gitlab.roboticplus.com:2022/robimweld/atfield.git"),]),
            new("Adam", [new("origin", "robimweld/adam", null, "http://gitlab.roboticplus.com:2022/robimweld/adam.git"),]),
            new("Lilith", [new("origin", "robimweld/lilith", null, "http://gitlab.roboticplus.com:2022/robimweld/lilith.git"),]),
            new("OtherGitHub", [new("origin", "owner/other", RepositoryPlatform.GitHub, "https://github.com/owner/other.git"),]),
        ];

        await service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        var selection = new WorkspaceRemoteSelection(service.State.Root!, "ATField", "origin", "robimweld/atfield");
        await service.ConnectAsync("glpat-intranet", true, null, CancellationToken.None, selection,
            RepositoryPlatform.GitLab, "http://gitlab.roboticplus.com:2022").ConfigureAwait(false);

        await WaitUntilAsync(() => service.State.Projects.Count == 3, TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        await Assert.That(service.State.Projects.Select(item => item.Registration.CheckoutPath).Order(StringComparer.Ordinal))
            .IsEquivalentTo(["Adam", "ATField", "Lilith",]);
        await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task RegisterWithExistingConnectionAlsoAutoAttachesRemainingMatchingSiblingsAsync()
    {
        using var fixture = new WorkspaceFixture(RepositoryPlatform.GitLab);
        var byPath = new Dictionary<string, NativeRepository>(StringComparer.Ordinal)
        {
            ["robimweld/adam"] = new(654, 870, "robimweld/adam", "development", true),
            ["robimweld/lilith"] = new(650, 870, "robimweld/lilith", "development", true),
        };
        var provider = new MultiRepoFakeProvider(RepositoryPlatform.GitLab, byPath);
        using var service = new WorkspaceService(
            fixture.Store,
            fixture, [fixture, provider,], fixture, fixture, NullLogger<WorkspaceService>.Instance, fixture.CatalogStore);
        fixture.DiscoveredCheckouts =
        [
            new("Adam", [new("origin", "robimweld/adam", null, "http://gitlab.roboticplus.com:2022/robimweld/adam.git"),]),
            new("Lilith", [new("origin", "robimweld/lilith", null, "http://gitlab.roboticplus.com:2022/robimweld/lilith.git"),]),
        ];
        provider.TransientFailure = new("Temporary failure", false, true);

        await service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await service.ConnectAsync("glpat-intranet", true, null, CancellationToken.None, null,
            RepositoryPlatform.GitLab, "http://gitlab.roboticplus.com:2022").ConfigureAwait(false);
        await Assert.That(service.State.Projects.Count).IsEqualTo(0);
        var connectionId = service.State.Connections.Single().Connection.Id;

        provider.TransientFailure = null;
        await service.RegisterAsync(Path.Combine(fixture.Root, "Adam"), "origin", connectionId, false, CancellationToken.None)
            .ConfigureAwait(false);

        await WaitUntilAsync(() => service.State.Projects.Count == 2, TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>A retired relink source reports its own diagnostic without preventing a sibling from attaching.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task RetiredCheckoutDoesNotPreventSiblingAttachmentAsync()
    {
        using var fixture = new WorkspaceFixture(RepositoryPlatform.GitLab);
        var group = Path.Combine(fixture.Root, "group");
        var source = Path.Combine(group, "a-retired");
        var replacement = Path.Combine(fixture.Root, "replacement");
        var sibling = Path.Combine(group, "z-sibling");
        const string server = "http://gitlab.example.test:2022";
        const string sourceRemote = server + "/group/source.git";
        var inspector = new GitCheckoutInspector();
        await fixture.InspectAsync(fixture.Root, source, CancellationToken.None).ConfigureAwait(false);
        await inspector.ConfigureRemoteAsync(fixture.Root, source, RepositoryPlatform.GitLab, sourceRemote, CancellationToken.None)
            .ConfigureAwait(false);
        var provider = new MultiRepoFakeProvider(RepositoryPlatform.GitLab, new(StringComparer.Ordinal)
        {
            ["group/source"] = new(654, 870, "group/source", "development", true),
            ["group/sibling"] = new(650, 870, "group/sibling", "development", true),
        });
        using var service = new WorkspaceService(new WorkspaceManifestStore(inspector, fixture.Relinks), fixture, [fixture, provider,],
            inspector, fixture, NullLogger<WorkspaceService>.Instance, fixture.CatalogStore);
        await service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await service.ConnectAsync("glpat-intranet", true, null, CancellationToken.None, null, RepositoryPlatform.GitLab, server)
            .ConfigureAwait(false);
        var connection = service.State.Connections.Single().Connection.Id;
        await fixture.InspectAsync(fixture.Root, replacement, CancellationToken.None).ConfigureAwait(false);
        await inspector.ConfigureRemoteAsync(fixture.Root, replacement, RepositoryPlatform.GitLab, sourceRemote, CancellationToken.None)
            .ConfigureAwait(false);
        await service.RegisterAsync(replacement, "origin", connection, true, CancellationToken.None).ConfigureAwait(false);
        await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await fixture.InspectAsync(fixture.Root, sibling, CancellationToken.None).ConfigureAwait(false);
        await inspector.ConfigureRemoteAsync(fixture.Root, sibling, RepositoryPlatform.GitLab, server + "/group/sibling.git",
            CancellationToken.None).ConfigureAwait(false);
        await service.OpenAsync(group, CancellationToken.None).ConfigureAwait(false);
        await service.DiscoverAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(service.State.Projects.Single().Registration.CheckoutPath).IsEqualTo("z-sibling");
        await Assert.That(service.State.DiscoveredCheckouts.Single(item => item.RelativePath == "a-retired").Diagnostic)
            .IsNotNull();
    }

    [Test]
    public async Task InitialIssueSyncPublishesBatchesProgressivelyAndPreservesStaleSnapshotOnFailureAsync()
    {
        using var fixture = new WorkspaceFixture(RepositoryPlatform.GitLab)
        {
            DiscoverCheckout = true,
            RemoteFullName = "group/sub/repo",
            RemoteAddress = "https://gitlab.com/group/sub/repo.git",
        };
        var provider = new StreamingFakeProvider();
        using var service = new WorkspaceService(
            fixture.Store,
            fixture, [fixture, provider,], fixture, fixture, NullLogger<WorkspaceService>.Instance, fixture.CatalogStore);

        await service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        var connectTask = service.ConnectAsync("glpat-stream", true, null, CancellationToken.None, null,
            RepositoryPlatform.GitLab, "https://gitlab.com");

        await provider.BatchOnePublished.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await WaitUntilAsync(() => service.State.Projects[0].Issues.Issues.Count == 1).ConfigureAwait(false);
        await Assert.That(service.State.Projects[0].Issues.State).IsEqualTo(IssueSyncState.Pending);

        provider.SecondBatchGate.TrySetResult();
        await connectTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await WaitUntilAsync(() => service.State.Projects[0].Issues.State == IssueSyncState.Fresh).ConfigureAwait(false);
        await Assert.That(service.State.Projects[0].Issues.Issues.Count).IsEqualTo(2);

        provider.FailAfterFirstBatch = true;
        var identity = service.State.Projects[0].Registration.Identity;
        await service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(service.State.Projects[0].Issues.State).IsEqualTo(IssueSyncState.Stale);
        await Assert.That(service.State.Projects[0].Issues.Issues.Count).IsEqualTo(2);
        await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private sealed class StreamingFakeProvider : IProjectProvider
    {
        public RepositoryPlatform Platform
        {
            get
            {
                return RepositoryPlatform.GitLab;
            }
        }

        public TaskCompletionSource BatchOnePublished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource SecondBatchGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool FailAfterFirstBatch { get; set; }

        public Task<NativeAccount> VerifyAccountAsync(Uri apiBaseUri, string token, CancellationToken cancellationToken)
        {
            return Task.FromResult(new NativeAccount(107, "gitlab-user"));
        }

        public Task<NativeRepository> FindRepositoryAsync(Uri apiBaseUri, string fullName, string token,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new NativeRepository(142, 103, fullName, "main", true));
        }

        public Task<NativeRepository> GetRepositoryAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken)
        {
            return Task.FromResult(new NativeRepository(id, 103, "group/sub/repo", "main", true));
        }

        public Task<string> GetTargetRevisionAsync(Uri apiBaseUri, long id, string branch, string token,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new string('e', 40));
        }

        public Task<IReadOnlyList<NativeIssue>> ListIssuesAsync(Uri apiBaseUri, long id, string token,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public async IAsyncEnumerable<IReadOnlyList<NativeIssue>> StreamIssuesAsync(Uri apiBaseUri, long id, string token,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            _ = apiBaseUri;
            _ = token;
            _ = id;
            yield return
            [
                new(1001, 1, "First", "Body 1", new Uri("https://gitlab.com/group/sub/repo/-/issues/1"), "open", null,
                    [], [], null, DateTimeOffset.UnixEpoch),
            ];
            BatchOnePublished.TrySetResult();
            await SecondBatchGate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (FailAfterFirstBatch)
            {
                throw new ProviderReadException("Temporary failure", false, true);
            }

            yield return
            [
                new(1002, 2, "Second", "Body 2", new Uri("https://gitlab.com/group/sub/repo/-/issues/2"), "open", null,
                    [], [], null, DateTimeOffset.UnixEpoch),
            ];
        }

        public Task<IssueChoices> ListChoicesAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken)
        {
            return Task.FromResult(new IssueChoices([], [], []));
        }
    }

    private sealed class MultiRepoFakeProvider(
        RepositoryPlatform platform,
        Dictionary<string, NativeRepository> repositories) : IProjectProvider
    {
        public RepositoryPlatform Platform { get; } = platform;

        public ProviderReadException? TransientFailure { get; set; }

        public Task<NativeAccount> VerifyAccountAsync(Uri apiBaseUri, string token, CancellationToken cancellationToken)
        {
            return Task.FromResult(new NativeAccount(103, "TedJin"));
        }

        public Task<NativeRepository> FindRepositoryAsync(Uri apiBaseUri, string fullName, string token,
            CancellationToken cancellationToken)
        {
            if (TransientFailure is { } failure)
            {
                throw failure;
            }

            return Task.FromResult(repositories[fullName]);
        }

        public Task<NativeRepository> GetRepositoryAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken)
        {
            return Task.FromResult(repositories.Values.Single(item => item.Id == id));
        }

        public Task<string> GetTargetRevisionAsync(Uri apiBaseUri, long id, string branch, string token,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new string('d', 40));
        }

        public Task<IReadOnlyList<NativeIssue>> ListIssuesAsync(Uri apiBaseUri, long id, string token,
            CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<NativeIssue>>([]);
        }

        public Task<IssueChoices> ListChoicesAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken)
        {
            return Task.FromResult(new IssueChoices([], [], []));
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTimeOffset.UtcNow.Add(timeout ?? TimeSpan.FromSeconds(5));
        while (!condition())
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new TimeoutException("Timed out waiting for expected workspace state.");
            }

            await Task.Delay(15).ConfigureAwait(false);
        }
    }

    private sealed class DelayedDiscoveryInspector : DevAgents.Application.Projects.IGitCheckoutInspector
    {
        private readonly List<GitCheckout> _items = [];

        private readonly TaskCompletionSource<IReadOnlyList<GitCheckout>> _gate =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        private IProgress<GitCheckout>? _progress;

        public int DiscoveryCalls { get; private set; }

        public Task<IReadOnlyList<GitCheckout>> PreviewAsync(string root, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<IReadOnlyList<GitCheckout>>([]);
        }

        public Task<string> ResolveWorkspaceRootAsync(string root, CancellationToken cancellationToken)
        {
            return Task.FromResult(DevAgents.Application.Workspaces.WorkspacePaths.Resolve(root, "."));
        }

        public Task<IReadOnlyList<GitCheckout>> DiscoverAsync(string root, CancellationToken cancellationToken)
        {
            DiscoveryCalls++;
            return _gate.Task.WaitAsync(cancellationToken);
        }

        public Task<IReadOnlyList<GitCheckout>> DiscoverAsync(string root, IProgress<GitCheckout>? progress,
            CancellationToken cancellationToken)
        {
            _progress = progress;
            return DiscoverAsync(root, cancellationToken);
        }

        public void Report(GitCheckout checkout)
        {
            _items.Add(checkout);
            _progress?.Report(checkout);
        }

        public void Complete()
        {
            _gate.TrySetResult(_items.ToArray());
        }

        public Task<GitCheckout> InspectAsync(string root, string checkout, CancellationToken cancellationToken)
        {
            return Task.FromResult(new GitCheckout(
                DevAgents.Application.Workspaces.WorkspacePaths.GetRelative(root, checkout), []));
        }

        public Task<GitCheckout> ConfigureRemoteAsync(string root, string checkout, RepositoryPlatform provider, string address,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<GuidanceObservation> InspectGuidanceAsync(string checkout, string branch, string revision,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<ProjectSetupObservation> InspectProjectSetupAsync(string checkout, string branch, string revision,
            ProjectSetupConfiguration? savedConfiguration, CancellationToken cancellationToken,
            string? defaultBranch = null, string? remoteName = null)
        {
            throw new NotSupportedException();
        }

        public Task<ProjectSetupConfiguration> DetectProjectSetupAsync(string checkout, string revision,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyDictionary<string, string>> ReadProjectContextFilesAsync(string checkout, string revision,
            IReadOnlyList<string> paths, int maxTotalBytes, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<bool> FetchRevisionAsync(string checkout, Uri repository, string revision, RepositoryPlatform provider, string token,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyDictionary<string, string>> ReadGuidanceAsync(string checkout, string branch, string revision,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<DevAgents.Application.Projects.PlanningCheckout> OpenPlanningCheckoutAsync(string checkout, string revision,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }
    }
}