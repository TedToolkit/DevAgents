using System.Text.Json;

using JKToolKit.CodexSDK.AppServer;

using TedToolkit.DevAgents.Application;

namespace TedToolkit.DevAgents.Tests;

internal sealed class AgentWorkflowTests
{
    [Test]
    public async Task InvalidWorkspaceDoesNotDispatchCodexAsync()
    {
        var workflow = new AgentWorkflow(new UndispatchedRuntime());
        var missingWorkspace = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());

        await Assert.That(() => workflow.AnalyzeAsync(missingWorkspace, "Review the repository.", null, CancellationToken.None))
            .Throws<DirectoryNotFoundException>();
    }

    [Test]
    public async Task RepeatedObjectiveReusesIssueWithoutDispatchingCodexAsync()
    {
        var issue = new RepositoryIssue(42, "Existing issue",
            "<!-- devagents:goal:BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD -->", false,
            new Uri("https://github.com/owner/project/issues/42"));
        var workflow = new IssueWorkflow(new AgentWorkflow(new UndispatchedRuntime()),
            new RepositoryCatalog([new ExistingIssueProvider(issue),]));
        var repository = new RepositoryReference(RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), "owner/project", "TOKEN");

        var result = await workflow.CreateAsync(repository, Environment.CurrentDirectory, "abc", CancellationToken.None)
            .ConfigureAwait(false);

        await Assert.That(result.Created).IsFalse();
        await Assert.That(result.Issue).IsEqualTo(issue);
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

    private sealed class UndispatchedRuntime : ICodexRuntime
    {
        public Task<CodexChatGptAccountInfo> CheckConnectionAsync(CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("The runtime must not be invoked during workspace validation.");
        }

        public Task<CodexTurnResult> RunReadOnlyAsync(
            string workingDirectory,
            string prompt,
            IProgress<string>? progress,
            CancellationToken cancellationToken,
            JsonElement? outputSchema = null,
            string? credentialVariable = null)
        {
            throw new InvalidOperationException("The runtime must not be invoked during workspace validation.");
        }
    }
}