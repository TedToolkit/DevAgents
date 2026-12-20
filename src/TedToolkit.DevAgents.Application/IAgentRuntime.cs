using TedToolkit.DevAgents.Application.Contracts;

namespace TedToolkit.DevAgents.Application;

public interface IAgentRuntime
{
    event EventHandler? CapabilitiesChanged;

    RuntimeKind Kind { get; }

    Task<RuntimeSnapshot> InspectAsync(string workingDirectory, CancellationToken cancellationToken);

    Task<RuntimeSnapshot> SignInAsync(IProgress<Uri> browser, CancellationToken cancellationToken);

    Task<AgentRunResult> RunReadOnlyAsync(AgentRunRequest request, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken);
}