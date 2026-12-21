namespace TedToolkit.DevAgents.Desktop;

internal sealed record LocalizedOption<T>(T Value, string Label)
{
    public override string ToString()
    {
        return Label;
    }
}