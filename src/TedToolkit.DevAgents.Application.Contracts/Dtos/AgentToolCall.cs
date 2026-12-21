namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record AgentToolCall(string Server, string Tool, AgentRunStatus Status);