// -----------------------------------------------------------------------
// <copyright file="ProviderTaskDeliveryPublisherTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests;

[NotInParallel("LoopbackHttp")]
internal sealed class ProviderTaskDeliveryPublisherTests
{
    [Test]
    [Arguments(RepositoryPlatform.GitHub)]
    [Arguments(RepositoryPlatform.GitLab)]
    public async Task BranchChangesRequireAnUnusedOrExclusivelyOwnedSourceAsync(RepositoryPlatform provider)
    {
        var server = new ProviderServer(provider);
        await using var lifetime = server.ConfigureAwait(false);
        var publisher = new ProviderTaskDeliveryPublisher();
        var fresh = server.Request(linked: false).Identity;
        var linked = server.Request(7).Identity;
        var ready = server.Draft(7, draft: false);
        server.SetCandidates();
        await publisher.VerifyBranchAccessAsync(fresh, null, "fixture", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => publisher.VerifyBranchAccessAsync(linked, 7, "fixture", CancellationToken.None))
            .Throws<InvalidOperationException>();

        server.SetCandidates(server.Draft(7));
        await Assert.That(() => publisher.VerifyBranchAccessAsync(fresh, null, "fixture", CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(() => publisher.VerifyBranchAccessAsync(fresh, 7, "fixture", CancellationToken.None))
            .Throws<InvalidOperationException>();
        await publisher.VerifyBranchAccessAsync(linked, null, "fixture", CancellationToken.None).ConfigureAwait(false);

        server.SetCandidates(ready, server.Draft(8, target: "release"));
        await Assert.That(() => publisher.VerifyBranchAccessAsync(linked, 7, "fixture", CancellationToken.None))
            .Throws<InvalidOperationException>();
        server.SetCandidates(ready, server.Draft(9, sourceProject: 42));
        await publisher.VerifyBranchAccessAsync(linked, 7, "fixture", CancellationToken.None).ConfigureAwait(false);
        server.Detail = server.Draft(7, target: "changed");
        await Assert.That(() => publisher.VerifyBranchAccessAsync(linked, 7, "fixture", CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(() => publisher.CloseUnmergedPullRequestAsync(linked, 7, "cancelled", "fixture", CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(server.Writes).IsEmpty();
    }

    [Test]
    [Arguments(RepositoryPlatform.GitHub)]
    [Arguments(RepositoryPlatform.GitLab)]
    public async Task CancellationRequiresConfirmedClosureAsync(RepositoryPlatform provider)
    {
        var server = new ProviderServer(provider);
        await using var lifetime = server.ConfigureAwait(false);
        var publisher = new ProviderTaskDeliveryPublisher();
        var linked = server.Request(7).Identity;
        server.SetCandidates(server.Draft(7));
        var refused = await publisher.CloseUnmergedPullRequestAsync(linked, 7, null, "fixture", CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(refused).IsFalse();
        server.UpdateResponse = server.Draft(7, open: false);
        var closed = await publisher.CloseUnmergedPullRequestAsync(linked, 7, null, "fixture", CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(closed).IsTrue();
    }

    [Test]
    [Arguments(RepositoryPlatform.GitHub, false)]
    [Arguments(RepositoryPlatform.GitHub, true)]
    [Arguments(RepositoryPlatform.GitLab, false)]
    [Arguments(RepositoryPlatform.GitLab, true)]
    public async Task ManualDraftIsNeverEditedAsync(RepositoryPlatform provider, bool stored)
    {
        var server = new ProviderServer(provider);
        await using var lifetime = server.ConfigureAwait(false);
        server.SetCandidates(server.Draft(7, body: "Manual proposal"));
        var request = server.Request(stored ? 7 : null);
        var publisher = new ProviderTaskDeliveryPublisher();

        await Assert.That(() => publisher.EnsureDraftPullRequestAsync(request, "fixture", CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(server.Writes).IsEmpty();
    }

    [Test]
    [Arguments(RepositoryPlatform.GitHub)]
    [Arguments(RepositoryPlatform.GitLab)]
    public async Task OnlyTheLinkedDraftIsUpdatedAsync(RepositoryPlatform provider)
    {
        var server = new ProviderServer(provider);
        await using var lifetime = server.ConfigureAwait(false);
        var publisher = new ProviderTaskDeliveryPublisher();
        var linked = server.Draft(7);
        var otherTarget = server.Draft(8, target: "release");
        var fork = server.Draft(9, sourceProject: 42);
        foreach (var order in new[] { new[] { otherTarget, fork, linked, }, [linked, fork, otherTarget,], })
        {
            server.SetCandidates(order);
            var result = await publisher.EnsureDraftPullRequestAsync(
                server.Request(), "fixture", CancellationToken.None).ConfigureAwait(false);
            await Assert.That(result.Number).IsEqualTo(7);
            await server.AssertWritesAsync().ConfigureAwait(false);
        }

        server.SetCandidates(linked);
        var stored = server.Request(7);
        _ = await publisher.EnsureDraftPullRequestAsync(stored, "fixture", CancellationToken.None).ConfigureAwait(false);
        await server.AssertWritesAsync().ConfigureAwait(false);
        if (provider == RepositoryPlatform.GitLab)
        {
            server.UpdateResponse = server.Draft(7, draft: false);
        }

        var ready = await publisher.MarkPullRequestReadyAsync(
            new(stored.Identity, 7, stored.Title, stored.Body), "fixture", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(ready.IsDraft).IsFalse();
        await server.AssertWritesAsync(promoted: true).ConfigureAwait(false);
    }

    [Test]
    [Arguments(RepositoryPlatform.GitHub)]
    [Arguments(RepositoryPlatform.GitLab)]
    public async Task CiReworkCanRepublishOnlyToTheLinkedReadyProposalAsync(RepositoryPlatform provider)
    {
        var server = new ProviderServer(provider);
        await using var lifetime = server.ConfigureAwait(false);
        var publisher = new ProviderTaskDeliveryPublisher();
        server.SetCandidates(server.Draft(7, draft: false));
        var stored = server.Request(7);
        await Assert.That(() => publisher.EnsureDraftPullRequestAsync(stored, "fixture", CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(server.Writes).IsEmpty();
        var result = await publisher.MarkPullRequestReadyAsync(
            new(stored.Identity, 7, stored.Title, stored.Body), "fixture", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.IsDraft).IsFalse();
        await server.AssertWritesAsync(alreadyReady: true).ConfigureAwait(false);
    }

    [Test]
    public async Task GitLabReadyResponseCannotRedirectDeliveryAsync()
    {
        var server = new ProviderServer(RepositoryPlatform.GitLab);
        await using var lifetime = server.ConfigureAwait(false);
        var publisher = new ProviderTaskDeliveryPublisher();
        server.SetCandidates(server.Draft(7));
        server.UpdateResponse = server.Draft(8, draft: false);
        var stored = server.Request(7);
        await Assert.That(() => publisher.MarkPullRequestReadyAsync(
            new(stored.Identity, 7, stored.Title, stored.Body), "fixture", CancellationToken.None))
            .Throws<InvalidOperationException>();
        await server.AssertWritesAsync(promoted: true).ConfigureAwait(false);
    }

    [Test]
    [Arguments(RepositoryPlatform.GitHub)]
    [Arguments(RepositoryPlatform.GitLab)]
    public async Task UnverifiedCandidatesCannotBeUpdatedOrReplacedAsync(RepositoryPlatform provider)
    {
        var server = new ProviderServer(provider);
        await using var lifetime = server.ConfigureAwait(false);
        var publisher = new ProviderTaskDeliveryPublisher();
        foreach (var candidate in new[]
        {
            server.Draft(7, target: "Main"),
            server.Draft(7, source: "Feature"),
            server.Draft(7, sourceProject: 42),
            server.Draft(7, targetProject: 42),
            server.Draft(7, open: false),
            server.Draft(7, body: "## Summary\\n\\nTask `&11`\\n"),
            server.Draft(7, url: "https://another.test/owner/repo/pull/7"),
            server.Draft(8),
        })
        {
            server.SetCandidates(candidate);
            await server.AssertRejectedAsync(publisher, server.Request()).ConfigureAwait(false);
            await server.AssertRejectedAsync(publisher, server.Request(7)).ConfigureAwait(false);
        }

        server.SetCandidates(server.Draft(7), server.Draft(8));
        await server.AssertRejectedAsync(publisher, server.Request()).ConfigureAwait(false);
        server.SetCandidates(server.Draft(7));
        await server.AssertRejectedAsync(publisher, server.Request(linked: false)).ConfigureAwait(false);
        await server.AssertRejectedAsync(publisher, server.Request(7, linked: false)).ConfigureAwait(false);
        var wrongHost = new Uri("https://another.test/owner/repo/pull/7");
        server.SetCandidates(server.Draft(7, url: wrongHost.AbsoluteUri));
        var stored = server.Request(7);
        await server.AssertRejectedAsync(publisher, stored with { Identity = stored.Identity with { Url = wrongHost, }, })
            .ConfigureAwait(false);
        server.SetCandidates(server.Draft(7));
        server.Detail = server.Draft(7, target: "changed");
        await server.AssertRejectedAsync(publisher, server.Request()).ConfigureAwait(false);
        server.Detail = null;
        server.SetCandidates();
        await server.AssertRejectedAsync(publisher, server.Request()).ConfigureAwait(false);
        await server.AssertRejectedAsync(publisher, server.Request(7)).ConfigureAwait(false);
    }

    [Test]
    [Arguments(RepositoryPlatform.GitHub, false)]
    [Arguments(RepositoryPlatform.GitLab, false)]
    [Arguments(RepositoryPlatform.GitHub, true)]
    [Arguments(RepositoryPlatform.GitLab, true)]
    public async Task FirstDeliveryCanCreateADraftAsync(RepositoryPlatform provider, bool fork)
    {
        var server = new ProviderServer(provider);
        await using var lifetime = server.ConfigureAwait(false);
        if (fork)
        {
            server.SetCandidates(server.Draft(8, sourceProject: 42));
        }

        var publisher = new ProviderTaskDeliveryPublisher();
        var request = server.Request(linked: false);
        await publisher.VerifyBranchAccessAsync(request.Identity, null, "fixture", CancellationToken.None).ConfigureAwait(false);
        var result = await publisher.EnsureDraftPullRequestAsync(request, "fixture", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.Number).IsEqualTo(7);
        await server.AssertWritesAsync(created: true).ConfigureAwait(false);
    }

    private sealed class ProviderServer : IAsyncDisposable
    {
        private readonly HttpListener _listener = new();

        private readonly Lock _acceptLock = new();

        private readonly Task _loop;

        private readonly Uri _address;

        private string[] _candidates = [];

        public ProviderServer(RepositoryPlatform provider)
        {
            using var socket = new TcpListener(IPAddress.Loopback, 0);
            socket.Start();
            var port = ((IPEndPoint)socket.LocalEndpoint).Port;
            socket.Stop();
            _address = new($"http://127.0.0.1:{port}/");
            _listener.Prefixes.Add(_address.AbsoluteUri);
            _listener.Start();
            Project = new(provider, provider == RepositoryPlatform.GitLab ? new Uri(_address, "team/api/v4/") : _address, 15);
            _loop = ServeAsync();
        }

        public RepositoryIdentity Project { get; }

        public string? Detail { get; set; }

        public string? UpdateResponse { get; set; }

        public List<string> Writes { get; } = [];

        public void SetCandidates(params string[] candidates)
        {
            _candidates = candidates;
        }

        public Uri Url(int number)
        {
            return Project.Provider == RepositoryPlatform.GitHub
                ? new(_address, $"owner/repo/pull/{number}")
                : new(_address, $"team/owner/repo/-/merge_requests/{number}");
        }

        public TaskDraftPullRequestRequest Request(int? number = null, bool linked = true)
        {
            return new(new(Project, 1, "feature", "main", linked ? Url(7) : null), "Title", "## Summary\n\nTask `&1`\n\nBody", number);
        }

        public async Task AssertRejectedAsync(ProviderTaskDeliveryPublisher publisher, TaskDraftPullRequestRequest request)
        {
            var error = await Assert.That(() => publisher.EnsureDraftPullRequestAsync(request, "fixture", CancellationToken.None))
                .Throws<InvalidOperationException>();
            await Assert.That(error!.Message).Contains("Reconcile");
            if (request.ExistingPullRequestNumber is { } number)
            {
                await Assert.That(() => publisher.MarkPullRequestReadyAsync(
                    new(request.Identity, number, request.Title, request.Body), "fixture", CancellationToken.None))
                    .Throws<InvalidOperationException>();
            }

            await Assert.That(Writes).IsEmpty();
        }

        public async Task AssertWritesAsync(bool created = false, bool promoted = false, bool alreadyReady = false)
        {
            if (Project.Provider == RepositoryPlatform.GitHub)
            {
                await Assert.That(Writes.Count).IsEqualTo(promoted ? 3 : 2);
                await Assert.That(Writes[0]).StartsWith(created ? "POST /repositories/15/pulls " : "PATCH /repositories/15/pulls/7 ");
                await Assert.That(Writes[1]).StartsWith("POST /repos/owner/repo/issues/7/assignees ");
                await Assert.That(Writes[1]).Contains("tester");
                if (promoted)
                {
                    await Assert.That(Writes[2]).StartsWith("POST /api/graphql ");
                    await Assert.That(Writes[2]).Contains("\"id\":\"PR_7\"");
                }
            }
            else
            {
                await Assert.That(Writes.Count).IsEqualTo(1);
                await Assert.That(Writes[0]).StartsWith(created
                    ? "POST /team/api/v4/projects/15/merge_requests "
                    : "PUT /team/api/v4/projects/15/merge_requests/7 ");
                using var payload = JsonDocument.Parse(Writes[0].Split(' ', 3)[2]);
                var title = promoted || alreadyReady ? "Title" : "Draft: Title";
                await Assert.That(payload.RootElement.GetProperty("title").GetString()).IsEqualTo(title);
                await Assert.That(payload.RootElement.GetProperty("assignee_id").GetInt64()).IsEqualTo(99L);
            }

            Writes.Clear();
        }

        public string Draft(int number, string body = "## Summary\\r\\n\\r\\nTask `&1`\\r\\n", string source = "feature",
            string target = "main", int sourceProject = 15, int targetProject = 15, bool open = true,
            bool draft = true, string? url = null)
        {
            url ??= Url(number).AbsoluteUri;
            var isDraft = draft ? "true" : "false";
            return Project.Provider == RepositoryPlatform.GitHub
                ? $$$"""
                    {"number":{{{number}}},"state":"{{{(open ? "open" : "closed")}}}","draft":{{{isDraft}}},
                     "html_url":"{{{url}}}","body":"{{{body}}}","node_id":"PR_{{{number}}}",
                     "head":{"ref":"{{{source}}}","repo":{"id":{{{sourceProject}}}}},
                     "base":{"ref":"{{{target}}}","repo":{"id":{{{targetProject}}}}} }
                    """
                : $$$"""
                    {"iid":{{{number}}},"state":"{{{(open ? "opened" : "closed")}}}","draft":{{{isDraft}}},
                     "web_url":"{{{url}}}","description":"{{{body}}}",
                     "source_branch":"{{{source}}}","target_branch":"{{{target}}}",
                     "source_project_id":{{{sourceProject}}},"target_project_id":{{{targetProject}}},"project_id":15}
                    """;
        }

        public async ValueTask DisposeAsync()
        {
            lock (_acceptLock)
            {
                _listener.Close();
            }

            await _loop.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        }

        private async Task<HttpListenerContext?> AcceptAsync()
        {
            Task<HttpListenerContext> pending;

            // Close must not run between checking the listener and registering the next accept.
            lock (_acceptLock)
            {
                if (!_listener.IsListening)
                {
                    return null;
                }

                pending = _listener.GetContextAsync();
            }

            try
            {
                return await pending.ConfigureAwait(false);
            }
            catch (Exception ex) when (!_listener.IsListening && ex is HttpListenerException or ObjectDisposedException)
            {
                return null;
            }
        }

        private async Task ServeAsync()
        {
            while (await AcceptAsync().ConfigureAwait(false) is { } context)
            {
                using var response = context.Response;
                var request = context.Request;
                var path = request.Url!.AbsolutePath;
                using var reader = new StreamReader(request.InputStream);
                var payload = await reader.ReadToEndAsync().ConfigureAwait(false);
                if (request.HttpMethod != "GET")
                {
                    Writes.Add($"{request.HttpMethod} {path} {payload}");
                }

                if (path.EndsWith("/7", StringComparison.Ordinal) && _candidates.Length == 0)
                {
                    response.StatusCode = 404;
                }

                var json = path.Split('/')[^1] switch
                {
                    "user" => """{"id":99,"login":"tester"}""",
                    "15" => """{"id":15,"name":"repo","owner":{"login":"owner"}}""",
                    "assignees" or "graphql" => "{}",
                    "7" when request.HttpMethod is "PUT" or "PATCH" && UpdateResponse is not null => UpdateResponse,
                    "pulls" or "merge_requests" when request.HttpMethod == "GET" => $"[{string.Join(',', _candidates)}]",
                    "7" => Detail ?? _candidates.FirstOrDefault(item => item.Contains(Url(7).AbsoluteUri, StringComparison.Ordinal))
                        ?? (_candidates.Length > 0 ? _candidates[0] : "{}"),
                    _ => Draft(7),
                };
                var bytes = Encoding.UTF8.GetBytes(json);

                // Keep consecutive provider writes independent of loopback connection reuse.
                response.KeepAlive = false;
                response.ContentType = "application/json";
                response.ContentLength64 = bytes.Length;
                await response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
            }
        }
    }
}