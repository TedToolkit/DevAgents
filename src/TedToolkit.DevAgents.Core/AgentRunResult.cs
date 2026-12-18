namespace TedToolkit.DevAgents.Core;

public sealed record AgentRunResult(string ThreadId, string TurnId, string Status, string Output, IReadOnlyList<AgentToolCall> ToolCalls)
{
    public bool IsCompleted
    {
        get
        {
            return Status == "completed";
        }
    }
}