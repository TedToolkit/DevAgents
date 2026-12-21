using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Runtimes;

public interface IAgentRuntime
{
    event EventHandler? CapabilitiesChanged;

    RuntimeKind Kind { get; }

    Task<RuntimeSnapshot> InspectAsync(string workingDirectory, string? credentialVariable, CancellationToken cancellationToken);

    Task<RuntimeSnapshot> SignInAsync(IProgress<Uri> browser, CancellationToken cancellationToken);

    Task<AgentRunResult> RunReadOnlyAsync(AgentRunRequest request, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken);
}