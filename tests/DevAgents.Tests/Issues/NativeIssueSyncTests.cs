// -----------------------------------------------------------------------
// <copyright file="NativeIssueSyncTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

using DevAgents.Application.Authorization;
using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;
using DevAgents.Infrastructure.Workspaces;

namespace DevAgents.Tests;

internal sealed class NativeIssueSyncTests
{
    [Test]
    public async Task ConflictingDuplicateRejectsIncompleteObservationAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        var project = fixture.Service.State.Projects[0].Registration;
        var issue = fixture.Issues[0];
        var same = IssueIntake.Observe([issue, issue,], project);
        await Assert.That(same.Count).IsEqualTo(1);
        await Assert.That(IssueIntake.Revision(issue, 42))
            .IsEqualTo("v1:1970-01-01T00:00:00.0000000Z:00e53e711bfb6247b006099cd5da3bbe4555bd3fb67637774a67eb233a913778");
        fixture.Issues = [issue, issue with { Body = "Changed", },];
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.Service.State.Projects[0].Issues.State)
            .IsEqualTo(DevAgents.Application.Contracts.Dtos.IssueSyncState.Stale);
    }

    [Test]
    [NotInParallel("LoopbackHttp")]
    public async Task ProjectOwnersUseSignedInGitHubOrganizationsAsync()
    {
        using var listener = StartListener(out var address);
        var provider = new GitHubProjectProvider(address);
        var operation = provider.ListProjectGroupsAsync(address, "fixture", CancellationToken.None);
        var request = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await Assert.That(request.Request.HttpMethod).IsEqualTo("GET");
        await Assert.That(request.Request.Url!.AbsolutePath).IsEqualTo("/user/orgs");
        await RespondAsync(request, """[{"id":22,"login":"team"}]""").ConfigureAwait(false);
        var owners = await operation.ConfigureAwait(false);
        await Assert.That(owners.Single()).IsEqualTo("team");
    }

    [Test]
    [NotInParallel("LoopbackHttp")]
    [Arguments("owner", true, "/user/repos")]
    [Arguments("group", false, "/orgs/group/repos")]
    public async Task CreatesEmptyRepositoryWithReviewedVisibilityAsync(string owner, bool isPrivate, string endpoint)
    {
        using var listener = StartListener(out var address);
        var provider = new GitHubProjectProvider(address);
        var account = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, address, 1, "owner");
        var plan = new ProjectLaunchPlan(account, "workspace", owner, "demo", isPrivate, "demo",
            new Dictionary<string, string>(), Guid.NewGuid());
        var operation = provider.CreateRepositoryAsync(address, plan, "fixture", CancellationToken.None);
        var request = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await Assert.That(request.Request.HttpMethod).IsEqualTo("POST");
        await Assert.That(request.Request.Url!.AbsolutePath).IsEqualTo(endpoint);
        using var body = await JsonDocument.ParseAsync(request.Request.InputStream).ConfigureAwait(false);
        await Assert.That(body.RootElement.GetProperty("private").GetBoolean()).IsEqualTo(isPrivate);
        await Assert.That(body.RootElement.GetProperty("name").GetString()).IsEqualTo("demo");
        await Assert.That(body.RootElement.GetProperty("description").GetString()).IsEqualTo(plan.CreationMarker);
        await RespondAsync(request, $$"""
            {"id":22,"name":"demo","full_name":"{{owner}}/demo","owner":{"id":7,"login":"{{owner}}"},"default_branch":"main"}
            """).ConfigureAwait(false);
        await Assert.That((await operation.ConfigureAwait(false)).FullName).IsEqualTo(plan.FullName);
    }

    [Test]
    [NotInParallel("LoopbackHttp")]
    [Arguments(false)]
    [Arguments(true)]
    public async Task NativeProviderReadsAllPagesByRepositoryIdAndExcludesPullRequestsAsync(bool openOnly)
    {
        using var listener = StartListener(out var address);

        var provider = new GitHubProjectProvider(address);
        var operation = openOnly ? ReadOpenAsync() : provider.ListIssuesAsync(address, 42, "fixture", CancellationToken.None);

        async Task<IReadOnlyList<NativeIssue>> ReadOpenAsync()
        {
            var result = new List<NativeIssue>();
            await foreach (var batch in provider.StreamOpenIssuesAsync(address, 42, "fixture", CancellationToken.None)
                .ConfigureAwait(false))
            {
                result.AddRange(batch);
            }

            return result;
        }

        var first = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await Assert.That(first.Request.Url!.AbsolutePath).IsEqualTo("/repositories/42/issues");
        await Assert.That(first.Request.Url.Query).Contains(openOnly ? "state=open" : "state=all");
        first.Response.Headers.Add("Link", $"<{address}repositories/42/issues?page=2>; rel=\"next\"");
        await RespondAsync(first, """
            [{"id":91,"number":1,"title":"Open","body":null,"state":"open","user":{"id":8,"login":"reporter"},"assignees":[{"id":7,"login":"owner"}],
              "labels":[{"id":3,"name":"bug","color":"123456"}],"type":{"name":"Bug","color":"red"},
              "issue_field_values":[
                {"issue_field_id":21,"issue_field_name":"Priority","data_type":"single_select","value":3,
                 "single_select_option":{"id":3,"name":"Medium","color":"yellow"}},
                {"issue_field_id":22,"issue_field_name":"Effort","data_type":"single_select","value":4,
                 "single_select_option":{"id":4,"name":"Large","color":"blue"}},
                {"issue_field_id":23,"issue_field_name":"Target date","data_type":"date","value":"2026-03-01"},
                {"issue_field_id":24,"issue_field_name":"Points","data_type":"number","value":5.5},
                {"issue_field_id":25,"issue_field_name":"Notes","data_type":"text","value":"Review required"},
                {"issue_field_id":26,"issue_field_name":"Areas","data_type":"multi_select","value":"1,2",
                 "multi_select_options":[{"id":1,"name":"UI","color":"pink"},{"id":2,"name":"API","color":"green"}]}],
              "html_url":"https://github.com/owner/repo/issues/1","created_at":"2025-12-01T00:00:00Z","updated_at":"2026-01-01T00:00:00Z"},
             {"id":92,"number":2,"pull_request":{}}]
            """).ConfigureAwait(false);
        var second = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await RespondAsync(second, """
            [{"id":93,"number":3,"title":"Closed","body":"","state":"closed","assignees":[],
              "labels":[],"html_url":"https://github.com/owner/repo/issues/3","updated_at":"2026-01-02T00:00:00Z"}]
            """).ConfigureAwait(false);
        var issues = await operation.ConfigureAwait(false);
        await Assert.That(issues.Count).IsEqualTo(openOnly ? 1 : 2);
        await Assert.That(issues[0].Assignees[0].Id).IsEqualTo(7);
        await Assert.That(issues[0].Author!.Login).IsEqualTo("reporter");
        await Assert.That(issues[0].Body).IsNull();
        await Assert.That(issues[0].Labels[0].Color).IsEqualTo("123456");
        await Assert.That(issues[0].IssueType).IsEqualTo("Bug");
        await Assert.That(issues[0].IssueTypeColor).IsEqualTo("red");
        await Assert.That(issues[0].CreatedAt).IsEqualTo(new DateTimeOffset(2025, 12, 1, 0, 0, 0, TimeSpan.Zero));
        await Assert.That(issues[0].Fields).IsEquivalentTo(new NativeIssueField[]
        {
            new(21, "Priority", "single_select", "Medium", "yellow"),
            new(22, "Effort", "single_select", "Large", "blue"),
            new(23, "Target date", "date", "2026-03-01"),
            new(24, "Points", "number", "5.5"),
            new(25, "Notes", "text", "Review required"),
            new(26, "Areas", "multi_select", "UI", "pink"),
            new(26, "Areas", "multi_select", "API", "green"),
        });
        if (openOnly)
        {
            return;
        }

        await Assert.That(issues[1].State).IsEqualTo("closed");
        await Assert.That(issues[1].IssueType).IsNull();
        await Assert.That(issues[1].Fields).IsNull();
        await Assert.That(issues[1].CreatedAt).IsNull();
    }

    [Test]
    [NotInParallel("LoopbackHttp")]
    public async Task ReadsNativeGitHubDiscussionByIssueNumberAsync()
    {
        using var listener = StartListener(out var address);
        var provider = new GitHubProjectProvider(address);
        var operation = provider.ListIssueCommentsAsync(address, 42, 5, "fixture", CancellationToken.None);
        var request = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await Assert.That(request.Request.Url!.AbsolutePath).IsEqualTo("/repositories/42/issues/5/comments");
        await RespondAsync(request, """
            [{"id":101,"body":"Discussion","user":{"id":6,"login":"alice"},"created_at":"2026-01-01T00:00:00Z",
              "updated_at":"2026-01-02T00:00:00Z","html_url":"https://github.com/owner/repo/issues/5#issuecomment-101"}]
            """).ConfigureAwait(false);
        var comment = (await operation.ConfigureAwait(false)).Single();
        await Assert.That(comment.Id).IsEqualTo(101L);
        await Assert.That(comment.Author!.Login).IsEqualTo("alice");
        await Assert.That(comment.Body).IsEqualTo("Discussion");
        await Assert.That(comment.UpdatedAt.Day).IsEqualTo(2);
    }

    [Test]
    [NotInParallel("LoopbackHttp")]
    [Arguments(403)]
    [Arguments(404)]
    public async Task InaccessibleMetadataResponseExplainsFineGrainedTokenScopeWithoutEchoingSecretAsync(int status)
    {
        using var listener = StartListener(out var address);
        var provider = new GitHubProjectProvider(address);
        var operation = provider.FindRepositoryAsync(address, "owner/repo", "fixture-secret", CancellationToken.None);
        var context = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        context.Response.StatusCode = status;
        await RespondAsync(context, """{"message":"Resource not accessible by personal access token"}""").ConfigureAwait(false);
        try
        {
            await operation.ConfigureAwait(false);
            throw new InvalidOperationException("A forbidden response must not establish repository access.");
        }
        catch (DevAgents.Application.Projects.ProviderReadException exception)
        {
            await Assert.That(exception.Message).Contains("repository metadata");
            await Assert.That(exception.Message).Contains("owner/repo");
            await Assert.That(exception.Message.Contains("resource owner", StringComparison.OrdinalIgnoreCase)).IsTrue();
            await Assert.That(exception.Message).Contains($"HTTP {status}");
            await Assert.That(exception.Message.Contains("fixture-secret", StringComparison.Ordinal)).IsFalse();
            await Assert.That(exception.AuthorityInvalid).IsFalse();
        }
    }

    [Test]
    [NotInParallel("LoopbackHttp")]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task BatchesRelationshipsAndKeepsRestIssuesWhenUnavailableAsync(bool denied, bool interrupted)
    {
        using var listener = StartListener(out var address);

        var provider = new GitHubProjectProvider(address);
        var operation = provider.ListIssuesAsync(address, 42, "fixture", CancellationToken.None);
        var rest = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await RespondAsync(rest, """
            [{"id":91,"node_id":"A","number":1,"title":"One","state":"open","html_url":"https://github.com/o/r/issues/1"},
             {"id":92,"node_id":"B","number":2,"title":"Two","state":"open","html_url":"https://github.com/o/r/issues/2"}]
            """).ConfigureAwait(false);

        var graph = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await Assert.That(graph.Request.Url!.AbsolutePath).IsEqualTo("/graphql");
        using var request = await JsonDocument.ParseAsync(graph.Request.InputStream).ConfigureAwait(false);
        await Assert.That(request.RootElement.GetProperty("variables").GetProperty("ids").GetArrayLength()).IsEqualTo(2);
        if (denied)
        {
            graph.Response.StatusCode = 403;
            await RespondAsync(graph, """{"message":"Forbidden"}""").ConfigureAwait(false);
            var degraded = await operation.ConfigureAwait(false);
            await Assert.That(degraded.Count).IsEqualTo(2);
            await Assert.That(degraded.All(item => item.Relationships is { IsComplete: false, })).IsTrue();
            return;
        }

        static object Link(int number)
        {
            return new
            {
                number,
                title = $"Related {number}",
                state = number == 5 ? "CLOSED" : "OPEN",
                url = $"https://github.com/org/other/issues/{number}",
                repository = new { name = "org/other", },
            };
        }

        static object Page(int number)
        {
            return new { nodes = new[] { Link(number), }, page = new { more = false, }, };
        }

        var first = new
        {
            parent = Link(3),
            children = new { nodes = new[] { Link(4), }, page = new { more = true, cursor = "next-page", }, },
            blockers = Page(5),
            blocking = Page(6),
        };
        var empty = new { nodes = Array.Empty<object>(), page = new { more = false, }, };
        var second = new { children = empty, blockers = empty, blocking = empty, };
        await RespondAsync(graph, JsonSerializer.Serialize(new { data = new { nodes = new object[] { first, second, }, }, }))
            .ConfigureAwait(false);
        var next = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        using var body = await JsonDocument.ParseAsync(next.Request.InputStream).ConfigureAwait(false);
        await Assert.That(body.RootElement.GetProperty("variables").GetProperty("cursor").GetString()).IsEqualTo("next-page");
        await Assert.That(body.RootElement.GetProperty("query").GetString()!).Contains("next: subIssues");
        if (interrupted)
        {
            next.Response.StatusCode = 403;
            await RespondAsync(next, """{"message":"Forbidden"}""").ConfigureAwait(false);
        }
        else
        {
            await RespondAsync(next, JsonSerializer.Serialize(new { data = new { node = new { next = Page(7), }, }, }))
                .ConfigureAwait(false);
        }

        var issues = await operation.ConfigureAwait(false);
        var links = issues[0].Relationships!;
        await Assert.That(links.IsComplete).IsEqualTo(!interrupted);
        await Assert.That(links.Parent!.Repository).IsEqualTo("org/other");
        await Assert.That(links.Parent.Number).IsEqualTo(3);
        await Assert.That(links.SubIssues[0].Number).IsEqualTo(4);
        await Assert.That(links.SubIssues.Count).IsEqualTo(interrupted ? 1 : 2);
        if (!interrupted)
        {
            await Assert.That(links.SubIssues[1].Number).IsEqualTo(7);
        }

        await Assert.That(links.BlockedBy.Single().State).IsEqualTo("closed");
        await Assert.That(links.Blocking.Single().Title).IsEqualTo("Related 6");
        await Assert.That(issues[1].Relationships!.IsComplete).IsTrue();
        await Assert.That(issues[1].Relationships!.Parent).IsNull();
        var cached = JsonSerializer.Deserialize<NativeIssue>(JsonSerializer.Serialize(issues[0]));
        await Assert.That(links.Matches(cached!.Relationships)).IsTrue();
    }

    private static HttpListener StartListener(out Uri address)
    {
        // The OS can reassign the port between releasing the probe and starting the HTTP listener.
        for (var attempt = 1; ; attempt++)
        {
            using var socket = new TcpListener(IPAddress.Loopback, 0);
            socket.Start();
            var port = ((IPEndPoint)socket.LocalEndpoint).Port;
            socket.Stop();
            address = new($"http://127.0.0.1:{port}/");
            var listener = new HttpListener();
            listener.Prefixes.Add(address.AbsoluteUri);
            try
            {
                listener.Start();
                return listener;
            }
            catch (HttpListenerException)
            {
                listener.Close();
                if (attempt >= 5)
                {
                    throw;
                }
            }
        }
    }

    private static async Task RespondAsync(HttpListenerContext context, string json)
    {
        using var response = context.Response;
        var bytes = Encoding.UTF8.GetBytes(json);
        response.KeepAlive = false;
        response.ContentType = "application/json";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
    }

    /// <summary>Uses native repository identity and refuses a mismatched receipt before the provider call.</summary>
    [Test]
    [NotInParallel("LoopbackHttp")]
    public async Task NativePublicationRequiresExactReceiptAndPostsApprovedPayloadAsync()
    {
        using var listener = StartListener(out var address);

        const string title = "Approved change";
        const string body = "Exact Markdown";
        var scope = new ChatContext(Guid.NewGuid(), new RepositoryIdentity(RepositoryPlatform.GitHub, address, 42));
        var receipt = new OwnerApprovalReceipt(scope, Guid.NewGuid(), 1, AgentEffect.WriteRemoteIssueOrComment,
            IssuePublication.PayloadDigest(title, body), "verified-context", DateTimeOffset.UtcNow);
        var provider = new GitHubProjectProvider(address);
        await Assert.That(() => provider.PublishAsync(receipt, title, "Changed", "fixture-secret", CancellationToken.None))
            .ThrowsException();
        var operation = provider.PublishAsync(receipt, title, body, "fixture-secret", CancellationToken.None);
        var context = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await Assert.That(context.Request.HttpMethod).IsEqualTo("POST");
        await Assert.That(context.Request.Url!.AbsolutePath).IsEqualTo("/repositories/42/issues");
        using var reader = new StreamReader(context.Request.InputStream);
        var requestBody = await reader.ReadToEndAsync().ConfigureAwait(false);
        using var payload = JsonDocument.Parse(requestBody);
        await Assert.That(payload.RootElement.GetProperty("title").GetString()).IsEqualTo(title);
        await Assert.That(payload.RootElement.GetProperty("body").GetString()).IsEqualTo(body);
        context.Response.StatusCode = 201;
        await RespondAsync(context, """
            {"id":91,"number":1,"title":"Approved change","body":"Exact Markdown","state":"open",
             "assignees":[],"labels":[],"html_url":"https://github.com/owner/repo/issues/1","updated_at":"2026-01-01T00:00:00Z"}
            """).ConfigureAwait(false);
        var issue = await operation.ConfigureAwait(false);
        await Assert.That(issue.Id).IsEqualTo(91);
        await Assert.That(issue.Body).IsEqualTo(body);
    }
}