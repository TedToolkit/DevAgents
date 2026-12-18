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
            CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("The runtime must not be invoked during workspace validation.");
        }
    }
}