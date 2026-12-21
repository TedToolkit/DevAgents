using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Contracts.Services;

public interface IAgentService
{
    Task<AgentRunResult> AnalyzeAsync(
        string workingDirectory, string prompt, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken);
}