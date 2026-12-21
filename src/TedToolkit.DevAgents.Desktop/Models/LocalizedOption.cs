namespace TedToolkit.DevAgents.Desktop.Models;

internal sealed record LocalizedOption<T>(T Value, string Label)
{
    public override string ToString()
    {
        return Label;
    }
}