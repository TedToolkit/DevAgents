// -----------------------------------------------------------------------
// <copyright file="GitLabProjectProviderTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net;
using System.Net.Sockets;
using System.Text;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;
using DevAgents.Infrastructure.Workspaces;

namespace DevAgents.Tests;

internal sealed class GitLabProjectProviderTests
{
    [Test]
    [NotInParallel("LoopbackHttp")]
    public async Task ProjectOwnersUseFullGitLabGroupPathsAsync()
    {
        using var server = new LoopbackServer();
        var endpoint = new Uri(server.Address, "team/api/v4/");
        var provider = new GitLabProjectProvider();
        var operation = provider.ListProjectGroupsAsync(endpoint, "fixture", CancellationToken.None);
        var request = await server.ReplyAsync("""
            [{"id":12,"name":"CLI","path":"cli","full_path":"tools/cli"}]
            """).ConfigureAwait(false);
        await Assert.That(request.Path).IsEqualTo("/team/api/v4/groups");
        var owners = await operation.ConfigureAwait(false);
        await Assert.That(owners.Single()).IsEqualTo("tools/cli");
    }

    [Test]
    [NotInParallel("LoopbackHttp")]
    public async Task ReadsNativeGitLabDiscussionByIssueIidAsync()
    {
        using var server = new LoopbackServer();
        var endpoint = new Uri(server.Address, "team/api/v4/");
        var provider = new GitLabProjectProvider();
        var operation = provider.ListIssueCommentsAsync(endpoint, 77, 9, "glpat-secret", CancellationToken.None);
        var request = await server.ReplyAsync("""
            [{"id":201,"body":"Clarification","author":{"id":55,"username":"alice","name":"Alice"},
              "created_at":"2026-01-01T00:00:00Z","updated_at":"2026-01-02T00:00:00Z","system":false}]
            """).ConfigureAwait(false);
        await Assert.That(request.Path).IsEqualTo("/team/api/v4/projects/77/issues/9/notes");
        var comment = (await operation.ConfigureAwait(false)).Single();
        await Assert.That(comment.Id).IsEqualTo(201L);
        await Assert.That(comment.Author!.Login).IsEqualTo("alice");
        await Assert.That(comment.Body).IsEqualTo("Clarification");
        await Assert.That(comment.UpdatedAt.Day).IsEqualTo(2);
    }

    [Test]
    [NotInParallel("LoopbackHttp")]
    public async Task VerifiesAccountAndFindsNestedSubgroupRepositoryWithSubpathAsync()
    {
        using var server = new LoopbackServer();
        var endpoint = new Uri(server.Address, "team/api/v4/");
        var provider = new GitLabProjectProvider();

        var accountTask = provider.VerifyAccountAsync(endpoint, "glpat-secret", CancellationToken.None);
        var userReq = await server.ReplyAsync("""{"id":55,"username":"alice"}""").ConfigureAwait(false);
        var account = await accountTask.ConfigureAwait(false);
        await Assert.That(userReq.Path).IsEqualTo("/team/api/v4/user");
        await Assert.That(account).IsEqualTo(new NativeAccount(55, "alice"));

        var repoTask = provider.FindRepositoryAsync(endpoint, "group/sub1/sub2/repo", "glpat-secret", CancellationToken.None);
        var repoReq = await server.ReplyAsync("""
            {
              "id": 77,
              "path_with_namespace": "group/sub1/sub2/repo",
              "visibility": "private",
              "default_branch": "development",
              "issues_enabled": true,
              "issues_access_level": "enabled",
              "owner": null,
              "namespace": { "id": 99, "name": "sub2", "path": "sub2", "full_path": "group/sub1/sub2" },
              "web_url": "http://127.0.0.1/team/group/sub1/sub2/repo"
            }
            """).ConfigureAwait(false);
        var repo = await repoTask.ConfigureAwait(false);
        await Assert.That(repoReq.Path).IsEqualTo("/team/api/v4/projects/group%2Fsub1%2Fsub2%2Frepo");
        var expected = new NativeRepository(77, 99, "group/sub1/sub2/repo", "development", true) { IsPrivate = true, };
        await Assert.That(repo).IsEqualTo(expected);

        var disabledTask = provider.GetRepositoryAsync(endpoint, 77, "glpat-secret", CancellationToken.None);
        var getReq = await server.ReplyAsync("""
            {
              "id": 77,
              "path_with_namespace": "group/sub1/sub2/repo",
              "visibility": "private",
              "default_branch": "development",
              "issues_enabled": true,
              "issues_access_level": "disabled",
              "owner": null,
              "namespace": { "id": 99 }
            }
            """).ConfigureAwait(false);
        var disabled = await disabledTask.ConfigureAwait(false);
        await Assert.That(getReq.Path).IsEqualTo("/team/api/v4/projects/77");
        await Assert.That(disabled.HasIssues).IsFalse();
    }

    [Test]
    [NotInParallel("LoopbackHttp")]
    public async Task ReadsTargetRevisionBranchCommitShaAsync()
    {
        using var server = new LoopbackServer();
        var endpoint = new Uri(server.Address, "api/v4/");
        var provider = new GitLabProjectProvider();
        var sha = new string('b', 40);

        var revisionTask = provider.GetTargetRevisionAsync(endpoint, 77, "development", "glpat-secret", CancellationToken.None);
        var request = await server.ReplyAsync($$$"""
            {"name":"development","commit":{"id":"{{{sha}}}"}}
            """).ConfigureAwait(false);
        var revision = await revisionTask.ConfigureAwait(false);

        await Assert.That(request.Path).IsEqualTo("/api/v4/projects/77/repository/branches/development");
        await Assert.That(revision).IsEqualTo(sha);
    }

    [Test]
    [NotInParallel("LoopbackHttp")]
    public async Task PaginatesIssuesAndResolvesLabelsAssigneesAndMilestonesAsync()
    {
        using var server = new LoopbackServer();
        var endpoint = new Uri(server.Address, "api/v4/");
        var provider = new GitLabProjectProvider();

        var issuesTask = provider.ListIssuesAsync(endpoint, 77, "glpat-secret", CancellationToken.None);
        await server.HandleAsync(context =>
        {
            var path = context.Request.Url!.AbsolutePath;
            var query = context.Request.Url.Query;
            if (path == "/api/v4/projects/77/labels")
            {
                return (200, null, """[{"id":10,"name":"bug","color":"#ff0000"},{"id":11,"name":"feat","color":"00ff00"}]""");
            }

            if (path == "/api/v4/projects/77/issues" && !query.Contains("page=2", StringComparison.Ordinal))
            {
                var headers = new Dictionary<string, string>()
                {
                    ["Link"] = $"<{server.Address}api/v4/projects/77/issues?page=2>; rel=\"next\"",
                    ["X-Next-Page"] = "2",
                };
                return (200, headers, """
                    [
                      {
                        "id": 9001,
                        "iid": 1,
                        "title": "Open issue",
                        "description": null,
                        "state": "opened",
                        "web_url": "http://127.0.0.1/group/repo/-/issues/1",
                        "assignees": [{"id": 55, "username": "alice"}],
                        "labels": ["bug"],
                        "milestone": {"id": 301, "iid": 5, "title": "v1.0", "state": "active"},
                        "created_at": "2025-12-01T00:00:00Z",
                        "updated_at": "2026-01-01T00:00:00Z"
                      }
                    ]
                    """);
            }

            if (path == "/api/v4/projects/77/issues" && query.Contains("page=2", StringComparison.Ordinal))
            {
                return (200, null, """
                    [
                      {
                        "id": 9002,
                        "iid": 2,
                        "title": "Closed issue",
                        "description": "",
                        "state": "closed",
                        "web_url": "http://127.0.0.1/group/repo/-/issues/2",
                        "assignees": [],
                        "labels": ["feat"],
                        "milestone": null,
                        "updated_at": "2026-01-02T00:00:00Z"
                      }
                    ]
                    """);
            }

            throw new InvalidOperationException($"Unexpected request: {context.Request.RawUrl}");
        }, 3).ConfigureAwait(false);

        var issues = await issuesTask.ConfigureAwait(false);
        await Assert.That(issues.Count).IsEqualTo(2);
        await Assert.That(issues[0].Id).IsEqualTo(9001);
        await Assert.That(issues[0].Number).IsEqualTo(1);
        await Assert.That(issues[0].State).IsEqualTo("open");
        await Assert.That(issues[0].Body).IsNull();
        await Assert.That(issues[0].CreatedAt).IsEqualTo(new DateTimeOffset(2025, 12, 1, 0, 0, 0, TimeSpan.Zero));
        await Assert.That(issues[0].Assignees.Single()).IsEqualTo(new NativeAccount(55, "alice"));
        await Assert.That(issues[0].Labels.Single()).IsEqualTo(new NativeLabel(10, "bug", "ff0000"));
        await Assert.That(issues[0].Milestone).IsEqualTo(new NativeMilestone(301, 5, "v1.0", "open"));
        await Assert.That(issues[1].Id).IsEqualTo(9002);
        await Assert.That(issues[1].Number).IsEqualTo(2);
        await Assert.That(issues[1].State).IsEqualTo("closed");
        await Assert.That(issues[1].Body).IsEqualTo("");
        await Assert.That(issues[1].Labels.Single()).IsEqualTo(new NativeLabel(11, "feat", "00ff00"));

        var choicesTask = provider.ListChoicesAsync(endpoint, 77, "glpat-secret", CancellationToken.None);
        await server.HandleAsync(context =>
        {
            var path = context.Request.Url!.AbsolutePath;
            if (path == "/api/v4/projects/77")
            {
                return (200, null, """
                    {"id":77,"path_with_namespace":"robimweld/weldone.instrumentality/weldone.lilith",
                     "default_branch":"development","issues_access_level":"enabled",
                     "namespace":{"id":870,"kind":"group","full_path":"robimweld/weldone.instrumentality"}}
                    """);
            }

            if (path == "/api/v4/projects/77/members/all")
            {
                return (200, null, """[{"id":55,"username":"alice"},{"id":55,"username":"alice"},{"id":56,"username":"bob"}]""");
            }

            if (path == "/api/v4/projects/77/labels")
            {
                return (200, null, """[{"id":10,"name":"bug","color":"#ff0000"}]""");
            }

            if (path == "/api/v4/projects/77/milestones")
            {
                return (200, null, """[{"id":301,"iid":5,"title":"v1.0","state":"active"}]""");
            }

            if (path == "/api/v4/groups/robimweld%2Fweldone.instrumentality/milestones")
            {
                return (200, null, """[{"id":302,"iid":6,"title":"Sprint 6","state":"active"}]""");
            }

            if (path == "/api/v4/groups/robimweld/milestones")
            {
                return (403, null, """{"message":"Forbidden"}""");
            }

            throw new InvalidOperationException($"Unexpected request: {context.Request.RawUrl}");
        }, 6).ConfigureAwait(false);

        var choices = await choicesTask.ConfigureAwait(false);
        await Assert.That(choices.Assignees.Count).IsEqualTo(2);
        await Assert.That(choices.Labels.Single()).IsEqualTo(new NativeLabel(10, "bug", "ff0000"));
        await Assert.That(choices.Milestones.Count).IsEqualTo(2);
        await Assert.That(choices.Milestones.Select(item => item.Id)).IsEquivalentTo([301L, 302L,]);
    }

    [Test]
    [NotInParallel("LoopbackHttp")]
    [Arguments(false)]
    [Arguments(true)]
    public async Task StreamsIssuesIncrementallyInBatchesAsync(bool openOnly)
    {
        using var server = new LoopbackServer();
        var endpoint = new Uri(server.Address, "api/v4/");
        var provider = new GitLabProjectProvider();
        var batches = new List<IReadOnlyList<NativeIssue>>();

        var streamTask = Task.Run(async () =>
        {
            var stream = openOnly ? provider.StreamOpenIssuesAsync(endpoint, 77, "glpat-secret", CancellationToken.None)
                : provider.StreamIssuesAsync(endpoint, 77, "glpat-secret", CancellationToken.None);
            await foreach (var batch in stream.ConfigureAwait(false))
            {
                batches.Add(batch);
            }
        });

        await server.HandleAsync(context =>
        {
            var path = context.Request.Url!.AbsolutePath;
            var query = context.Request.Url.Query;
            if (path == "/api/v4/projects/77/labels")
            {
                return (200, null, """[{"id":10,"name":"bug","color":"#ff0000"}]""");
            }

            if (path == "/api/v4/projects/77/issues" && !query.Contains("page=2", StringComparison.Ordinal))
            {
                if (openOnly && !query.Contains("state=opened", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("Open Issue synchronization did not apply the provider state filter.");
                }

                var headers = new Dictionary<string, string>()
                {
                    ["Link"] = $"<{server.Address}api/v4/projects/77/issues?page=2>; rel=\"next\"",
                    ["X-Next-Page"] = "2",
                };
                var items = Enumerable.Range(1, 20).Select(index => $$"""
                    {"id":{{9000 + index}},"iid":{{index}},"title":"Issue {{index}}","description":null,"state":"opened",
                     "web_url":"http://127.0.0.1/group/repo/-/issues/{{index}}","assignees":[],"labels":["bug"],
                     "milestone":null,"updated_at":"2026-01-01T00:00:00Z"}
                    """);
                return (200, headers, "[" + string.Join(',', items) + "]");
            }

            if (path == "/api/v4/projects/77/issues" && query.Contains("page=2", StringComparison.Ordinal))
            {
                return (200, null, """
                    [{"id":9021,"iid":21,"title":"Issue 21","description":null,"state":"closed",
                      "web_url":"http://127.0.0.1/group/repo/-/issues/21","assignees":[],"labels":[],
                      "milestone":null,"updated_at":"2026-01-02T00:00:00Z"}]
                    """);
            }

            throw new InvalidOperationException($"Unexpected request: {context.Request.RawUrl}");
        }, 3).ConfigureAwait(false);

        await streamTask.ConfigureAwait(false);
        await Assert.That(batches.Count).IsEqualTo(openOnly ? 1 : 2);
        await Assert.That(batches[0].Count).IsEqualTo(20);
        if (openOnly)
        {
            return;
        }

        await Assert.That(batches[1].Count).IsEqualTo(1);
    }

    [Test]
    [NotInParallel("LoopbackHttp")]
    [Arguments(401, true, false)]
    [Arguments(403, false, false)]
    [Arguments(404, false, false)]
    [Arguments(429, false, true)]
    [Arguments(500, false, true)]
    public async Task MapsGitLabHttpErrorsToProviderReadExceptionWithoutLeakingSecretAsync(
        int status, bool expectedAuthorityInvalid, bool expectedTransient)
    {
        using var server = new LoopbackServer();
        var endpoint = new Uri(server.Address, "api/v4/");
        var provider = new GitLabProjectProvider();
        var operation = provider.FindRepositoryAsync(endpoint, "group/sub/repo", "glpat-secret-token", CancellationToken.None);
        await server.ReplyAsync("""{"message":"error"}""", status).ConfigureAwait(false);

        try
        {
            await operation.ConfigureAwait(false);
            throw new InvalidOperationException("Expected ProviderReadException.");
        }
        catch (ProviderReadException exception)
        {
            await Assert.That(exception.AuthorityInvalid).IsEqualTo(expectedAuthorityInvalid);
            await Assert.That(exception.Transient).IsEqualTo(expectedTransient);
            await Assert.That(exception.Message.Contains("glpat-secret-token", StringComparison.Ordinal)).IsFalse();
        }
    }

    private sealed class LoopbackServer : IDisposable
    {
        private readonly HttpListener _listener = new();

        public LoopbackServer()
        {
            using var socket = new TcpListener(IPAddress.Loopback, 0);
            socket.Start();
            var port = ((IPEndPoint)socket.LocalEndpoint).Port;
            socket.Stop();
            Address = new($"http://127.0.0.1:{port}/");
            _listener.Prefixes.Add(Address.AbsoluteUri);
            _listener.Start();
        }

        public Uri Address { get; }

        public async Task<(string Path, string Method)> ReplyAsync(string json, int statusCode = 200)
        {
            var context = await _listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
            var path = context.Request.Url!.AbsolutePath;
            var method = context.Request.HttpMethod;
            await WriteResponseAsync(context, statusCode, null, json).ConfigureAwait(false);
            return (path, method);
        }

        public async Task HandleAsync(
            Func<HttpListenerContext, (int StatusCode, Dictionary<string, string>? Headers, string Json)> handler,
            int expectedRequests)
        {
            for (var index = 0; index < expectedRequests; index++)
            {
                var context = await _listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
                var (statusCode, headers, json) = handler(context);
                await WriteResponseAsync(context, statusCode, headers, json).ConfigureAwait(false);
            }
        }

        public void Dispose()
        {
            _listener.Close();
        }

        private static async Task WriteResponseAsync(HttpListenerContext context, int statusCode,
            Dictionary<string, string>? headers, string json)
        {
            using var response = context.Response;
            response.StatusCode = statusCode;
            if (headers is not null)
            {
                foreach (var pair in headers)
                {
                    response.Headers.Add(pair.Key, pair.Value);
                }
            }

            var bytes = Encoding.UTF8.GetBytes(json);
            response.ContentType = "application/json";
            response.ContentLength64 = bytes.Length;
            await response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
        }
    }
}