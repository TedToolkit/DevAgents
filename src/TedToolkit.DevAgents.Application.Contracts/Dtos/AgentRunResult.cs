namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record AgentRunResult(
    RuntimeKind Runtime, string? ModelId, string? ReasoningEffort, string? SessionId, string? RunId,
    AgentRunStatus Status, bool IsPartial, string? FinalResponse, IReadOnlyList<AgentToolCall> ToolCalls, string? Diagnostic);