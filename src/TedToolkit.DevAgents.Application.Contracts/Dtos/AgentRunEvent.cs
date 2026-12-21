namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record AgentRunEvent(string? Text, AgentToolCall? ToolCall = null);