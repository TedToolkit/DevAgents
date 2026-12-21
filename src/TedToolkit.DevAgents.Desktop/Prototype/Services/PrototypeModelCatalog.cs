namespace TedToolkit.DevAgents.Desktop.Prototype.Services;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal static class PrototypeModelCatalog
{
    public static IReadOnlyList<string> ForRuntime(string runtime)
    {
        return runtime switch
        {
            "Codex" => ["Provider default", "GPT-5.4", "GPT-5.4 mini",],
            "Claude Code" => ["Provider default", "Sonnet", "Opus",],
            "Antigravity" => ["Provider default", "Gemini Pro", "Gemini Flash",],
            _ => ["Inherit model",],
        };
    }
}