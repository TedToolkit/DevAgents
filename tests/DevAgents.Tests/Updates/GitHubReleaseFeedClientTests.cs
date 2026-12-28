// -----------------------------------------------------------------------
// <copyright file="GitHubReleaseFeedClientTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net;
using System.Security.Cryptography;
using System.Text;

using DevAgents.Application.Updates;
using DevAgents.Infrastructure.Updates;

namespace DevAgents.Tests.Updates;

[NotInParallel("LoopbackHttp")]
internal sealed class GitHubReleaseFeedClientTests
{
    [Test]
    public async Task ListsReleasesFollowsRedirectsAndVerifiesDownloadedSha256Async()
    {
        var payload = "hello-devagents-update"u8.ToArray();
        var expectedSha = Convert.ToHexStringLower(SHA256.HashData(payload));

        using var cdnListener = LoopbackHttpListener.Start(out var cdn, includeLocalhost: true);
        var cdnTask = Task.Run(async () =>
        {
            var context = await cdnListener.GetContextAsync().ConfigureAwait(false);
            context.Response.StatusCode = 200;
            context.Response.ContentLength64 = payload.Length;
            await context.Response.OutputStream.WriteAsync(payload).ConfigureAwait(false);
            context.Response.Close();
        });

        using var apiListener = LoopbackHttpListener.Start(out var api, includeLocalhost: true);
        var apiTask = Task.Run(async () =>
        {
            for (var i = 0; i < 2; i++)
            {
                var context = await apiListener.GetContextAsync().ConfigureAwait(false);
                if (context.Request.Url?.AbsolutePath == "/releases")
                {
                    var json = $$"""
                        [{
                          "tag_name": "2026.12.23.1",
                          "html_url": "http://localhost:{{api.Port}}/html",
                          "draft": false,
                          "prerelease": false,
                          "body": "Notes",
                          "assets": [{
                            "name": "asset.bin",
                            "browser_download_url": "http://127.0.0.1:{{api.Port}}/download/asset.bin",
                            "size": {{payload.Length}}
                          }]
                        }]
                        """;
                    var bytes = Encoding.UTF8.GetBytes(json);
                    context.Response.StatusCode = 200;
                    await context.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
                    context.Response.Close();
                }
                else
                {
                    context.Response.StatusCode = 302;
                    context.Response.RedirectLocation = $"http://localhost:{cdn.Port}/signed-blob";
                    context.Response.Close();
                }
            }
        });

        var options = new UpdateFeedOptions(
            new(api, "releases"),
            UpdateFeedOptions.DefaultReleasesPageUri,
            TimeSpan.FromSeconds(10),
            "2026.12.21.40",
            Path.GetTempPath());
        using var client = new GitHubReleaseFeedClient(options);

        var list = await client.ListReleasesAsync(options.ReleasesApiUri, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(list.Found).IsTrue();

        var tempDir = Path.Combine(Path.GetTempPath(), $"devagents-feed-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dest = Path.Combine(tempDir, "asset.bin");
            var asset = list.Releases[0].Assets![0];
            var actualSha = await client.DownloadAssetAsync(asset, dest, null, CancellationToken.None)
                .ConfigureAwait(false);

            await Task.WhenAll(apiTask, cdnTask).ConfigureAwait(false);
            await Assert.That(actualSha).IsEqualTo(expectedSha);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Test]
    public async Task ReportsHttpFailureWhenFeedReturnsErrorStatusAsync()
    {
        using var listener = LoopbackHttpListener.Start(out var address);
        var serverTask = Task.Run(async () =>
        {
            var context = await listener.GetContextAsync().ConfigureAwait(false);
            context.Response.StatusCode = (int)HttpStatusCode.ServiceUnavailable;
            context.Response.Close();
        });

        var options = new UpdateFeedOptions(
            new(address, "releases"),
            UpdateFeedOptions.DefaultReleasesPageUri,
            TimeSpan.FromSeconds(10),
            "2026.12.21.40",
            Path.GetTempPath());
        using var client = new GitHubReleaseFeedClient(options);

        var response = await client.ListReleasesAsync(options.ReleasesApiUri, CancellationToken.None)
            .ConfigureAwait(false);
        await serverTask.ConfigureAwait(false);

        await Assert.That(response.Found).IsFalse();
        await Assert.That(response.FailureReason).Contains("503");
    }
}