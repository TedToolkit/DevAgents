namespace TedToolkit.DevAgents.Desktop;

internal sealed record RuntimeOption(string? Id, string Text)
{
    public override string ToString()
    {
        return Text;
    }
}