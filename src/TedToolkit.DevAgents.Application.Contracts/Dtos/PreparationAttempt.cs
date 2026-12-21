namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record PreparationAttempt(DateTimeOffset StartedAt, RuntimeKind? Runtime, string? ModelId,
    string? SessionId, string? RunId, string? Diagnostic, string? ReasoningEffort = null,
    IReadOnlyList<AgentToolCall>? ToolCalls = null, IReadOnlyList<PreparationTarget>? Targets = null,
    string? StructuredProposal = null);