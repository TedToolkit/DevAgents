// -----------------------------------------------------------------------
// <copyright file="RepositoryProviderTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Infrastructure;

namespace TedToolkit.DevAgents.Tests;

internal sealed class RepositoryProviderTests
{
    [Test]
    public async Task GitLabPreservesCustomPortPathAndNestedProjectAsync()
    {
        using var server = new LocalServer();
        var response = server.ReplyAsync("""
            {"id":15,"path_with_namespace":"group/subgroup/project","default_branch":"development",
             "web_url":"https://gitlab.example.test/team/group/subgroup/project"}
            """);
        var repository = new RepositoryReference(RepositoryPlatform.GitLab, new Uri(server.Address, "team/api/v4/"),
            "group/subgroup/project", "");

        var result = await new GitLabRepositoryProvider().InspectAsync(repository, CancellationToken.None).ConfigureAwait(false);
        var request = await response.ConfigureAwait(false);

        await Assert.That(request.Path).IsEqualTo("/team/api/v4/projects/group%2Fsubgroup%2Fproject");
        await Assert.That(result.DefaultBranch).IsEqualTo("development");
    }

    [Test]
    public async Task GitHubReadsProjectMetadataFromItsApiAsync()
    {
        using var server = new LocalServer();
        var response = server.ReplyAsync("""
            {"full_name":"owner/project","default_branch":"main","html_url":"https://github.com/owner/project"}
            """);
        var repository = new RepositoryReference(RepositoryPlatform.GitHub, server.Address, "owner/project", "");

        var result = await new GitHubRepositoryProvider().InspectAsync(repository, CancellationToken.None).ConfigureAwait(false);
        var request = await response.ConfigureAwait(false);

        await Assert.That(request.Path).IsEqualTo("/repos/owner/project");
        await Assert.That(result.Name).IsEqualTo("owner/project");
        await Assert.That(result.DefaultBranch).IsEqualTo("main");
    }

    [Test]
    public async Task GitHubIssueListExcludesPullRequestsAsync()
    {
        using var server = new LocalServer();
        var response = server.ReplyAsync("""
            [{"number":1,"title":"Issue","body":null,"state":"open","html_url":"https://github.com/owner/project/issues/1"},
             {"number":2,"pull_request":{}}]
            """);
        var repository = new RepositoryReference(RepositoryPlatform.GitHub, server.Address, "owner/project", "");

        var issues = await new GitHubRepositoryProvider().ListIssuesAsync(repository, CancellationToken.None).ConfigureAwait(false);
        var request = await response.ConfigureAwait(false);

        await Assert.That(issues.Count).IsEqualTo(1);
        await Assert.That(issues[0].Number).IsEqualTo(1);
        await Assert.That(request.Path).Contains("state=all");
    }

    [Test]
    public async Task GitLabCreatesIssueOnCustomInstanceAsync()
    {
        using var server = new LocalServer();
        var projectResponse = server.ReplyAsync("""
            {"id":15,"path_with_namespace":"group/subgroup/project","default_branch":"development",
             "web_url":"https://gitlab.example.test/team/group/subgroup/project"}
            """);
        var variable = "DEVAGENTS_TEST_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(variable, "test-token");
        try
        {
            var repository = new RepositoryReference(RepositoryPlatform.GitLab, new Uri(server.Address, "team/api/v4/"),
                "group/subgroup/project", variable);
            var operation = new GitLabRepositoryProvider().CreateIssueAsync(repository, "Improve tests", "Acceptance criteria",
                CancellationToken.None);
            var projectRequest = await projectResponse.ConfigureAwait(false);
            var request = await server.ReplyAsync("""
                {"iid":7,"title":"Improve tests","description":"Acceptance criteria","state":"opened",
                 "web_url":"https://gitlab.example.test/team/group/subgroup/project/-/issues/7"}
                """).ConfigureAwait(false);
            var result = await operation.ConfigureAwait(false);

            await Assert.That(projectRequest.Path).IsEqualTo("/team/api/v4/projects/group%2Fsubgroup%2Fproject");
            await Assert.That(result.Number).IsEqualTo(7);
            await Assert.That(request.Path).IsEqualTo("/team/api/v4/projects/15/issues");
            await Assert.That(request.Method).IsEqualTo("POST");
            using var payload = JsonDocument.Parse(request.Body);
            await Assert.That(payload.RootElement.GetProperty("description").GetString()).IsEqualTo("Acceptance criteria");
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }

    private sealed class LocalServer : IDisposable
    {
        private readonly HttpListener _listener = new();

        public LocalServer()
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

        public async Task<(string Path, string Method, string Body)> ReplyAsync(string body)
        {
            var context = await _listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
            using var reader = new StreamReader(context.Request.InputStream);
            var requestBody = await reader.ReadToEndAsync().ConfigureAwait(false);
            using var response = context.Response;
            var bytes = Encoding.UTF8.GetBytes(body);
            response.ContentType = "application/json";
            response.ContentLength64 = bytes.Length;
            await response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
            return (context.Request.RawUrl!, context.Request.HttpMethod, requestBody);
        }

        public void Dispose()
        {
            _listener.Close();
        }
    }
}