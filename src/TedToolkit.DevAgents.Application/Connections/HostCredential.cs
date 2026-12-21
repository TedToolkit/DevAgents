namespace TedToolkit.DevAgents.Application.Connections;

public sealed class HostCredential(string token, bool sessionOnly)
{
    public string Token { get; } = token;

    public bool SessionOnly { get; } = sessionOnly;
}