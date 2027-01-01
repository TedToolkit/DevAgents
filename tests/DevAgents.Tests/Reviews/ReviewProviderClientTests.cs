// -----------------------------------------------------------------------
// <copyright file="ReviewProviderClientTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net;
using System.Text;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;
using DevAgents.Application.Reviews;
using DevAgents.Infrastructure.Reviews;

namespace DevAgents.Tests;

internal sealed class ReviewProviderClientTests
{
    [Test]
    public async Task GitHubClientFetchesFilesAndThreadsPublishesBatchedReviewAndResolvesThreadAsync()
    {
        var requests = new List<(HttpMethod Method, string Uri, string Body)>();
        using var handler = new StubHttpMessageHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            var body = req.Content is null ? "" : req.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            requests.Add((req.Method, uri, body));

            if (req.Method == HttpMethod.Get && uri.EndsWith("/pulls/42", StringComparison.Ordinal))
            {
                return JsonResponse("""
                    {
                      "base": { "sha": "base111", "repo": { "name": "DevAgents", "owner": { "login": "TedToolkit" } } },
                      "head": { "sha": "head222" }
                    }
                    """);
            }

            if (req.Method == HttpMethod.Get && uri.Contains("/pulls/42/files", StringComparison.Ordinal))
            {
                return JsonResponse("""
                    [
                      {
                        "filename": "src/App.cs",
                        "status": "modified",
                        "additions": 1,
                        "deletions": 0,
                        "changes": 1,
                        "patch": "@@ -1,1 +1,2 @@\n line1\n+line2",
                        "blob_url": "https://github.com/TedToolkit/DevAgents/blob/head222/src/App.cs"
                      }
                    ]
                    """);
            }

            if (req.Method == HttpMethod.Post && uri.EndsWith("/graphql", StringComparison.Ordinal)
                && body.Contains("reviewThreads", StringComparison.Ordinal))
            {
                return JsonResponse("""
                    {
                      "data": {
                        "repository": {
                          "pullRequest": {
                            "reviewThreads": {
                              "nodes": [
                                {
                                  "id": "PRRT_1",
                                  "isResolved": false,
                                  "isOutdated": false,
                                  "path": "src/App.cs",
                                  "diffSide": "RIGHT",
                                  "line": 2,
                                  "originalLine": 2,
                                  "comments": {
                                    "nodes": [
                                      {
                                        "databaseId": 9001,
                                        "body": "Please add null check",
                                        "createdAt": "2026-12-28T00:00:00Z",
                                        "author": { "login": "owner" }
                                      }
                                    ]
                                  }
                                }
                              ]
                            }
                          }
                        }
                      }
                    }
                    """);
            }

            if (req.Method == HttpMethod.Post && uri.EndsWith("/pulls/42/reviews", StringComparison.Ordinal))
            {
                return JsonResponse("""{ "id": 777 }""");
            }

            if (req.Method == HttpMethod.Post && uri.EndsWith("/graphql", StringComparison.Ordinal)
                && body.Contains("resolveReviewThread", StringComparison.Ordinal))
            {
                return JsonResponse("""{ "data": { "resolveReviewThread": { "thread": { "id": "PRRT_1", "isResolved": true } } } }""");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        using var client = new GitHubReviewProviderClient(http);
        var project = new RepositoryIdentity(RepositoryPlatform.GitHub, new("https://api.github.com"), 123);
        var currentUser = new NativeAccount(1, "owner");

        var snapshot = await client.FetchSnapshotAsync(project, 42, "tok", currentUser, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(snapshot.BaseSha).IsEqualTo("base111");
        await Assert.That(snapshot.HeadSha).IsEqualTo("head222");
        await Assert.That(snapshot.Files.Single().Path).IsEqualTo("src/App.cs");
        await Assert.That(snapshot.Threads.Single().ThreadId).IsEqualTo("PRRT_1");
        await Assert.That(snapshot.Threads.Single().IsAuthoredByCurrentUser).IsTrue();

        var publishResult = await client.PublishReviewAsync(
            project,
            42,
            new ReviewProviderPublishPayload(
                "head222",
                "base111",
                null,
                "Looks good",
                ReviewVerdict.RequestChanges,
                [new("f1", "src/App.cs", ReviewDiffSide.Right, 2, null, "Fix this"),]),
            "tok",
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(publishResult.NativeReviewId).IsEqualTo("777");

        var reviewReq = requests.Single(r => r.Uri.EndsWith("/pulls/42/reviews", StringComparison.Ordinal));
        using var sentDoc = JsonDocument.Parse(reviewReq.Body);
        await Assert.That(sentDoc.RootElement.GetProperty("event").GetString()).IsEqualTo("REQUEST_CHANGES");
        await Assert.That(sentDoc.RootElement.GetProperty("commit_id").GetString()).IsEqualTo("head222");
        await Assert.That(sentDoc.RootElement.GetProperty("comments").GetArrayLength()).IsEqualTo(1);

        var resolved = await client.ResolveThreadsAsync(project, 42, ["PRRT_1",], "tok", CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(resolved["PRRT_1"]).IsNull();
    }

    [Test]
    public async Task GitLabClientFetchesDiffsAndDiscussionsPublishesAndResolvesAsync()
    {
        var requests = new List<(HttpMethod Method, string Uri, string Body)>();
        using var handler = new StubHttpMessageHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            var body = req.Content is null ? "" : req.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            requests.Add((req.Method, uri, body));

            if (req.Method == HttpMethod.Get && uri.EndsWith("/merge_requests/17", StringComparison.Ordinal))
            {
                return JsonResponse("""
                    {
                      "sha": "glhead",
                      "diff_refs": { "base_sha": "glbase", "start_sha": "glstart", "head_sha": "glhead" }
                    }
                    """);
            }

            if (req.Method == HttpMethod.Get && uri.Contains("/merge_requests/17/diffs", StringComparison.Ordinal))
            {
                return JsonResponse("""
                    [
                      {
                        "new_path": "src/Service.cs",
                        "old_path": "src/Service.cs",
                        "new_file": false,
                        "deleted_file": false,
                        "renamed_file": false,
                        "diff": "@@ -5,1 +5,2 @@\n a\n+b"
                      }
                    ]
                    """);
            }

            if (req.Method == HttpMethod.Get && uri.Contains("/merge_requests/17/discussions", StringComparison.Ordinal))
            {
                return JsonResponse("""
                    [
                      {
                        "id": "disc-1",
                        "notes": [
                          {
                            "id": 31,
                            "system": false,
                            "resolvable": true,
                            "resolved": false,
                            "body": "Check edge case",
                            "created_at": "2026-12-28T00:00:00Z",
                            "author": { "id": 1, "username": "alice" },
                            "position": { "new_path": "src/Service.cs", "new_line": 6 }
                          }
                        ]
                      }
                    ]
                    """);
            }

            if (req.Method == HttpMethod.Post && uri.EndsWith("/merge_requests/17/discussions", StringComparison.Ordinal))
            {
                return JsonResponse("""{ "id": "disc-new" }""");
            }

            if (req.Method == HttpMethod.Post && uri.EndsWith("/merge_requests/17/notes", StringComparison.Ordinal))
            {
                return JsonResponse("""{ "id": 555 }""");
            }

            if (req.Method == HttpMethod.Post && uri.EndsWith("/merge_requests/17/approve", StringComparison.Ordinal))
            {
                return JsonResponse("""{ "approved": true }""");
            }

            if (req.Method == HttpMethod.Put && uri.EndsWith("/merge_requests/17/discussions/disc-1", StringComparison.Ordinal))
            {
                return JsonResponse("""{ "id": "disc-1" }""");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        using var client = new GitLabReviewProviderClient(http);
        var project = new RepositoryIdentity(RepositoryPlatform.GitLab, new("https://gitlab.example.com/api/v4"), 99);

        var snapshot = await client.FetchSnapshotAsync(project, 17, "gltok", new(1, "alice"), CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(snapshot.BaseSha).IsEqualTo("glbase");
        await Assert.That(snapshot.StartSha).IsEqualTo("glstart");
        await Assert.That(snapshot.Files.Single().Insertions).IsEqualTo(1);
        await Assert.That(snapshot.Threads.Single().IsAuthoredByCurrentUser).IsTrue();

        var publishResult = await client.PublishReviewAsync(
            project,
            17,
            new ReviewProviderPublishPayload(
                "glhead",
                "glbase",
                "glstart",
                "Approved",
                ReviewVerdict.Approve,
                [new("f1", "src/Service.cs", ReviewDiffSide.Right, 6, null, "Note"),]),
            "gltok",
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(publishResult.NativeReviewId).IsEqualTo("555");
        await Assert.That(requests.Any(r => r.Uri.EndsWith("/approve", StringComparison.Ordinal))).IsTrue();

        var resolved = await client.ResolveThreadsAsync(project, 17, ["disc-1",], "gltok", CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(resolved["disc-1"]).IsNull();
    }

    [Test]
    public async Task GitLabCountsWholeDiffBeforeTruncationAndPagesByRawFileCountAsync()
    {
        var pages = new List<string>();
        using var handler = new StubHttpMessageHandler(request =>
        {
            var uri = request.RequestUri!;
            if (!uri.AbsolutePath.EndsWith("/diffs", StringComparison.Ordinal))
            {
                return JsonResponse(uri.AbsolutePath.EndsWith("/discussions", StringComparison.Ordinal) ? "[]" : "{}");
            }

            pages.Add(uri.Query);
            if (pages.Count == 1)
            {
                var entries = Enumerable.Range(1, 99).Select(i => $$"""{"new_path":"file-{{i}}"}""");
                return JsonResponse("[" + string.Join(',', entries) + ",{}]");
            }

            var prefix = new string('x', 120_000);
            return JsonResponse($$"""[{"new_path":"last","diff":"{{prefix}}\n+tail"}]""");
        });
        using var http = new HttpClient(handler);
        using var client = new GitLabReviewProviderClient(http);
        var project = new RepositoryIdentity(RepositoryPlatform.GitLab, new("https://gitlab.example/api/v4/"), 1);
        var snapshot = await client.FetchSnapshotAsync(project, 2, "token", null, CancellationToken.None)
            .ConfigureAwait(false);

        await Assert.That(pages).IsEquivalentTo(["?per_page=100&page=1", "?per_page=100&page=2",]);
        await Assert.That(snapshot.Files.Count).IsEqualTo(100);
        var last = snapshot.Files[^1];
        await Assert.That(last.Path).IsEqualTo("last");
        await Assert.That(last.Insertions).IsEqualTo(1);
        await Assert.That(last.IsTruncated).IsTrue();
        await Assert.That(last.UnifiedDiff.Length).IsEqualTo(120_000);
        await Assert.That(last.Notice).Contains("display limit");
    }

    [Test]
    [Arguments(HttpStatusCode.ServiceUnavailable)]
    [Arguments(HttpStatusCode.TooManyRequests)]
    public async Task TransientHeadReadRetriesWithFreshRequestAsync(HttpStatusCode failure)
    {
        var calls = 0;
        using var handler = new StubHttpMessageHandler(_ => ++calls == 1
            ? new HttpResponseMessage(failure)
            : JsonResponse("""{"head":{"sha":"verified"}}"""));
        using var http = new HttpClient(handler);
        using var client = new GitHubReviewProviderClient(http);
        var project = new RepositoryIdentity(RepositoryPlatform.GitHub, new("https://api.github.com/"), 42);
        var head = await ReadRetry.ExecuteAsync(() => client.GetCurrentHeadShaAsync(project, 42, "token", CancellationToken.None),
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(head).IsEqualTo("verified");
        await Assert.That(calls).IsEqualTo(2);
    }

    private static HttpResponseMessage JsonResponse(string json)
    {
        return new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json"), };
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(handler(request));
        }
    }
}