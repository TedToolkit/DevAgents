namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeIssue(int Number, string Title, string Author, string Body)
{
    public string Reference
    {
        get
        {
            return $"#{Number}";
        }
    }
}