namespace TedToolkit.DevAgents.Desktop.Models;

internal sealed record RuntimeOption(string? Id, string Text)
{
    public override string ToString()
    {
        return Text;
    }
}