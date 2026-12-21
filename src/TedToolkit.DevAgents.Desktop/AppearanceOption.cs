namespace TedToolkit.DevAgents.Desktop;

internal sealed record AppearanceOption<T>(T Value, string Label)
{
    public override string ToString()
    {
        return Label;
    }
}