namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record GitCheckout(string RelativePath, IReadOnlyList<GitRemote> Remotes, string? Diagnostic = null,
    bool HasOtherRemotes = false)
{
    public bool HasConfiguredRemotes
    {
        get
        {
            return Remotes.Count > 0 || HasOtherRemotes;
        }
    }
}