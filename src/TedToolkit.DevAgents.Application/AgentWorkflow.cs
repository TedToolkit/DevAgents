using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Core;

namespace TedToolkit.DevAgents.Application;

[Singleton]
public sealed class AgentWorkflow(IAgentRuntime runtime)
{
    public Task<AgentConnection> CheckConnectionAsync(in CancellationToken cancellationToken)
    {
        return runtime.CheckConnectionAsync(cancellationToken);
    }

    public Task<AgentRunResult> AnalyzeAsync(
        AgentTask task,
        IProgress<string>? progress,
        in CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentException.ThrowIfNullOrWhiteSpace(task.Prompt);
        ArgumentException.ThrowIfNullOrWhiteSpace(task.WorkingDirectory);

        var fullPath = Path.GetFullPath(task.WorkingDirectory);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException("The selected workspace does not exist.");
        }

        return runtime.RunReadOnlyAsync(task with { WorkingDirectory = fullPath }, progress, cancellationToken);
    }
}