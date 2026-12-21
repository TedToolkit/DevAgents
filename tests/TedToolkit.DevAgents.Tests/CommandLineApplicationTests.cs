// -----------------------------------------------------------------------
// <copyright file="CommandLineApplicationTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Agents;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Contracts.Services;
using TedToolkit.DevAgents.Application.EntryPoints;
using TedToolkit.DevAgents.Application.Runtimes;

namespace TedToolkit.DevAgents.Tests;

internal sealed class CommandLineApplicationTests
{
    [Test]
    public async Task OnlyExactCommandShapesAreHandledAsync()
    {
        await Assert.That(CommandLineApplication.CanHandle(["--check-codex",])).IsTrue();
        await Assert.That(CommandLineApplication.CanHandle(["--analyze", "workspace", "prompt",])).IsTrue();
        await Assert.That(CommandLineApplication.CanHandle(["--create-issue", "GitHub", "url", "project", "token", "workspace", "goal",]))
            .IsTrue();
        await Assert.That(CommandLineApplication.CanHandle([])).IsFalse();
        await Assert.That(CommandLineApplication.CanHandle(["--prototype",])).IsFalse();
        await Assert.That(CommandLineApplication.CanHandle(["--analyze", "workspace",])).IsFalse();
    }

    [Test]
    public async Task CheckingSubscriptionDoesNotDispatchAnAgentAsync()
    {
        var fixture = new RuntimeFixture();
        fixture.Snapshot = fixture.Snapshot with
        {
            Usage = fixture.Snapshot.Usage with { PaidFallbackExcluded = false, },
        };
        using var runtime = new RuntimeService(fixture, fixture, new RuntimeTestClock(RuntimeFixture.ObservedAt));
        var application = new CommandLineApplication(runtime, new AgentWorkflow(fixture, runtime), new CapturedIssues(false));
        var output = new StringWriter();
        await using var outputLifetime = output.ConfigureAwait(false);
        var error = new StringWriter();
        await using var errorLifetime = error.ConfigureAwait(false);
        var result = await application.RunAsync(["--check-codex",], output, error, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains("Codex: Connected");
        await Assert.That(output.ToString()).Contains("Included-only execution cannot be established");
        await Assert.That(error.ToString()).IsEqualTo("");
        await Assert.That(fixture.RunCalls).IsEqualTo(0);
    }

    [Test]
    [Arguments(false, 0)]
    [Arguments(true, 1)]
    public async Task AnalysisExitCodeReflectsCompletenessAsync(bool partial, int expected)
    {
        var fixture = new RuntimeFixture();
        fixture.Result = fixture.Result with { IsPartial = partial, };
        using var runtime = new RuntimeService(fixture, fixture, new RuntimeTestClock(RuntimeFixture.ObservedAt));
        var application = new CommandLineApplication(runtime, new AgentWorkflow(fixture, runtime), new CapturedIssues(false));
        var output = new StringWriter();
        await using var outputLifetime = output.ConfigureAwait(false);
        var error = new StringWriter();
        await using var errorLifetime = error.ConfigureAwait(false);
        var result = await application.RunAsync(
                ["--analyze", Environment.CurrentDirectory, "Review",], output, error, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(result).IsEqualTo(expected);
        await Assert.That(fixture.RunCalls).IsEqualTo(1);
        await Assert.That(output.ToString()).Contains("MCP passenger/workspace: Completed");
        await Assert.That(error.ToString()).IsEqualTo("");
    }

    [Test]
    [Arguments(true, "Created")]
    [Arguments(false, "Reused")]
    public async Task IssueCommandDelegatesToApplicationServiceAsync(bool created, string action)
    {
        var fixture = new RuntimeFixture();
        using var runtime = new RuntimeService(fixture, fixture, new RuntimeTestClock(RuntimeFixture.ObservedAt));
        var issues = new CapturedIssues(created);
        var application = new CommandLineApplication(runtime, new AgentWorkflow(fixture, runtime), issues);
        string[] args = ["--create-issue", "gitlab", "https://gitlab.example/api/v4/", "group/project", "TOKEN", "workspace", "goal",];
        var output = new StringWriter();
        await using var outputLifetime = output.ConfigureAwait(false);
        var error = new StringWriter();
        await using var errorLifetime = error.ConfigureAwait(false);
        var result = await application.RunAsync(args, output, error, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result).IsEqualTo(0);
        await Assert.That(issues.Repository).IsEqualTo(new RepositoryReference(RepositoryPlatform.GitLab,
            new Uri("https://gitlab.example/api/v4/"), "group/project", "TOKEN"));
        await Assert.That(issues.Workspace).IsEqualTo("workspace");
        await Assert.That(issues.Objective).IsEqualTo("goal");
        await Assert.That(output.ToString()).Contains($"{action} #42: Test issue");
        await Assert.That(error.ToString()).IsEqualTo("");
    }

    private sealed class CapturedIssues(bool created) : IIssueService
    {
        public RepositoryReference? Repository { get; private set; }

        public string? Workspace { get; private set; }

        public string? Objective { get; private set; }

        public Task<(RepositoryIssue Issue, bool Created)> CreateAsync(
            RepositoryReference repository, string workingDirectory, string objective, CancellationToken cancellationToken)
        {
            Repository = repository;
            Workspace = workingDirectory;
            Objective = objective;
            var issue = new RepositoryIssue(42, "Test issue", "Body", false, new Uri("https://gitlab.example/group/project/-/issues/42"));
            return Task.FromResult((issue, created));
        }
    }
}