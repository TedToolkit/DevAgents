namespace TedToolkit.DevAgents.Core;

public sealed record AgentConnection(string Authentication, string Detail, bool IsAvailable)
{
    public bool CanUseSubscription
    {
        get
        {
            return IsAvailable && Authentication == "chatgpt";
        }
    }
}