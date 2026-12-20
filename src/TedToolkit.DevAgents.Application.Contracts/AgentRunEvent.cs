namespace TedToolkit.DevAgents.Application.Contracts;

public sealed record AgentRunEvent(string? Text, AgentToolCall? ToolCall = null);