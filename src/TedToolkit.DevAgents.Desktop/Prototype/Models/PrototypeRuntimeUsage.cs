namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

internal sealed record PrototypeRuntimeUsage(string Runtime, string ShortWindow, string Week, string Reset)
{
    public string Tooltip
    {
        get
        {
            return $"{Runtime} · sample quota used: short window {ShortWindow}, week {Week}";
        }
    }
}