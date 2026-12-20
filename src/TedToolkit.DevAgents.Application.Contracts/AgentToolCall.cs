namespace TedToolkit.DevAgents.Application.Contracts;

public sealed record AgentToolCall(string Server, string Tool, AgentRunStatus Status);