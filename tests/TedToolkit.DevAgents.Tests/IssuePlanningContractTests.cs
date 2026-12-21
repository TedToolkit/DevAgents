// -----------------------------------------------------------------------
// <copyright file="IssuePlanningContractTests.cs" company="TedToolkit">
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

internal sealed class IssuePlanningContractTests
{
    /// <summary>Prevents publication for partial, failed, malformed or uninspected results.</summary>
    [Test]
    [Arguments(AgentRunStatus.Failed, false, true, true)]
    [Arguments(AgentRunStatus.Completed, true, true, true)]
    [Arguments(AgentRunStatus.Completed, false, false, true)]
    [Arguments(AgentRunStatus.Completed, false, true, false)]
    public async Task InvalidAgentResultCannotPublishAsync(AgentRunStatus status, bool partial, bool inspected, bool valid)
    {
        var runtime = new RuntimeFixture();
        var response = valid ? "{\"title\":\"New issue\",\"body\":\"Details\",\"existingIssueNumber\":null}" : "{}";
        runtime.Result = runtime.Result with
        {
            Status = status,
            IsPartial = partial,
            FinalResponse = response,
            ToolCalls = inspected ? runtime.Result.ToolCalls : [],
        };
        using var settings = new RuntimeService(runtime, runtime, new RuntimeTestClock(RuntimeFixture.ObservedAt));
        var provider = new ControlledProvider();
        var workflow = new IssueWorkflow(new AgentWorkflow(runtime, settings), new RepositoryCatalog([provider,]));
        var reference = new RepositoryReference(RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), "owner/repo", "TOKEN");
        await Assert.That(() => workflow.CreateAsync(reference, Environment.CurrentDirectory, "Plan feature", CancellationToken.None))
            .ThrowsException();
        await Assert.That(provider.Created).IsEqualTo(0);
    }

    /// <summary>Validates a completed structured proposal, retains the scoped request and publishes through the repository provider once.</summary>
    [Test]
    public async Task ValidAgentResultPublishesAsync()
    {
        var runtime = new RuntimeFixture();
        runtime.Result = runtime.Result with
        {
            FinalResponse = "{\"title\":\"New issue\",\"body\":\"Details\",\"existingIssueNumber\":null}",
        };
        using var settings = new RuntimeService(runtime, runtime, new RuntimeTestClock(RuntimeFixture.ObservedAt));
        var provider = new ControlledProvider();
        var workflow = new IssueWorkflow(new AgentWorkflow(runtime, settings), new RepositoryCatalog([provider,]));
        var reference = new RepositoryReference(RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), "owner/repo", "TOKEN");
        var result = await workflow.CreateAsync(reference, Environment.CurrentDirectory, "Plan feature", CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(result.Created).IsTrue();
        await Assert.That(provider.Created).IsEqualTo(1);
        await Assert.That(runtime.LastRequest?.OutputSchema).IsNotNull();
        await Assert.That(runtime.LastRequest?.CredentialVariable).IsEqualTo("TOKEN");
        await Assert.That(runtime.LastInspectionCredential).IsEqualTo("TOKEN");
        await Assert.That(result.Issue.Body.Contains("devagents:goal:", StringComparison.Ordinal)).IsTrue();
    }

    private sealed class ControlledProvider : IRepositoryProvider
    {
        public RepositoryPlatform Platform
        {
            get
            {
                return RepositoryPlatform.GitHub;
            }
        }

        public int Created { get; private set; }

        public Task<RepositorySnapshot> InspectAsync(RepositoryReference repository, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyList<RepositoryIssue>> ListIssuesAsync(RepositoryReference repository, CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<RepositoryIssue>>([]);
        }

        public Task<RepositoryIssue> CreateIssueAsync(
            RepositoryReference repository, string title, string body, CancellationToken cancellationToken)
        {
            Created++;
            return Task.FromResult(new RepositoryIssue(1, title, body, false, new Uri("https://github.com/owner/repo/issues/1")));
        }
    }
}