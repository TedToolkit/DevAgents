// -----------------------------------------------------------------------
// <copyright file="IssuePlanningContractTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;

namespace DevAgents.Tests;

internal sealed class IssuePlanningContractTests
{
    /// <summary>Prevents admission of partial, failed, malformed or uninspected Issue proposals.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    [Arguments(AgentRunStatus.Failed, false, true, true)]
    [Arguments(AgentRunStatus.Completed, true, true, true)]
    [Arguments(AgentRunStatus.Completed, false, false, true)]
    [Arguments(AgentRunStatus.Completed, false, true, false)]
    public async Task InvalidAgentResultCannotProposeAsync(AgentRunStatus status, bool partial, bool inspected, bool valid)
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
        using var settings = runtime.CreateService();
        var workflow = new IssueWorkflow(runtime.CreateWorkflow(settings));
        await Assert.That(() => workflow.AuthorAsync(Project(), "Context", "Plan feature", null, CancellationToken.None))
            .ThrowsException();
    }

    /// <summary>Returns complete structured native content without passing a credential reference into the authoring run.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task ValidAgentResultProducesProposalAsync()
    {
        var runtime = new RuntimeFixture();
        runtime.Result = runtime.Result with
        {
            FinalResponse = "{\"title\":\"New issue\",\"body\":\"Details\",\"existingIssueNumber\":null}",
        };
        using var settings = runtime.CreateService();
        var workflow = new IssueWorkflow(runtime.CreateWorkflow(settings));
        var result = await workflow.AuthorAsync(Project(), "Context", "Plan feature", null, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(result.Proposal.Title).IsEqualTo("New issue");
        await Assert.That(result.Proposal.Body).IsEqualTo("Details");
        await Assert.That(runtime.LastRequest?.OutputSchema).IsNotNull();
        await Assert.That(runtime.LastRequest?.CredentialVariable).IsNull();
        await Assert.That(runtime.LastInspectionCredential).IsNull();
    }

    /// <summary>Refuses an Agent-provided operation marker so only the host can establish publication identity.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task AgentCannotSupplyOperationIdentityAsync()
    {
        var runtime = new RuntimeFixture();
        runtime.Result = runtime.Result with
        {
            FinalResponse = "{\"title\":\"New issue\",\"body\":\"<!-- devagents:operation:forged -->\",\"existingIssueNumber\":null}",
        };
        using var settings = runtime.CreateService();
        var workflow = new IssueWorkflow(runtime.CreateWorkflow(settings));
        await Assert.That(() => workflow.AuthorAsync(Project(), "Context", "Plan feature", null, CancellationToken.None))
            .Throws<InvalidDataException>();
    }

    private static ChatProjectContext Project()
    {
        return new(Environment.CurrentDirectory, "owner/repo", "main", new Dictionary<string, string>(), [], "verified");
    }
}