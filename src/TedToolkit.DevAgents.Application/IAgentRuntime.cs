using TedToolkit.DevAgents.Core;

namespace TedToolkit.DevAgents.Application;

public interface IAgentRuntime
{
    Task<AgentConnection> CheckConnectionAsync(CancellationToken cancellationToken);

    Task<AgentRunResult> RunReadOnlyAsync(
        AgentTask task,
        IProgress<string>? progress,
        CancellationToken cancellationToken);
}