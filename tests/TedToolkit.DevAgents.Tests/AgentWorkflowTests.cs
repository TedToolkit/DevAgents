// -----------------------------------------------------------------------
// <copyright file="AgentWorkflowTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Agents;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Issues;
using TedToolkit.DevAgents.Application.Repositories;
using TedToolkit.DevAgents.Application.Runtimes;

namespace TedToolkit.DevAgents.Tests;

internal sealed class AgentWorkflowTests
{
    [Test]
    public async Task InvalidWorkspaceDoesNotDispatchCodexAsync()
    {
        var runtime = new RuntimeFixture();
        using var settings = new RuntimeService(runtime, runtime, new RuntimeTestClock(RuntimeFixture.ObservedAt));
        var workflow = new AgentWorkflow(runtime, settings);
        var missingWorkspace = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());

        await Assert.That(() => workflow.AnalyzeAsync(missingWorkspace, "Review the repository.", null, CancellationToken.None))
            .Throws<DirectoryNotFoundException>();
        await Assert.That(runtime.InspectCalls).IsEqualTo(0);
        await Assert.That(runtime.RunCalls).IsEqualTo(0);
    }

    [Test]
    public async Task RepeatedObjectiveReusesIssueWithoutDispatchingCodexAsync()
    {
        var issue = new RepositoryIssue(42, "Existing issue",
            "<!-- devagents:goal:BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD -->", false,
            new Uri("https://github.com/owner/project/issues/42"));
        var runtime = new RuntimeFixture();
        using var settings = new RuntimeService(runtime, runtime, new RuntimeTestClock(RuntimeFixture.ObservedAt));
        var workflow = new IssueWorkflow(new AgentWorkflow(runtime, settings),
            new RepositoryCatalog([new ExistingIssueProvider(issue),]));
        var repository = new RepositoryReference(RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), "owner/project", "TOKEN");

        var result = await workflow.CreateAsync(repository, Environment.CurrentDirectory, "abc", CancellationToken.None)
            .ConfigureAwait(false);

        await Assert.That(result.Created).IsFalse();
        await Assert.That(result.Issue).IsEqualTo(issue);
        await Assert.That(runtime.InspectCalls).IsEqualTo(0);
        await Assert.That(runtime.RunCalls).IsEqualTo(0);
    }

    private sealed class ExistingIssueProvider(RepositoryIssue issue) : IRepositoryProvider
    {
        public RepositoryPlatform Platform
        {
            get
            {
                return RepositoryPlatform.GitHub;
            }
        }

        public Task<RepositorySnapshot> InspectAsync(RepositoryReference repository, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException();
        }

        public Task<IReadOnlyList<RepositoryIssue>> ListIssuesAsync(RepositoryReference repository, CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<RepositoryIssue>>([issue,]);
        }

        public Task<RepositoryIssue> CreateIssueAsync(
            RepositoryReference repository, string title, string body, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("The existing issue must be reused.");
        }
    }
}