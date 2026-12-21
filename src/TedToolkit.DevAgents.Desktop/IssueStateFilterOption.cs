namespace TedToolkit.DevAgents.Desktop;

internal sealed record IssueStateFilterOption(string? Value, string Label)
{
    public override string ToString()
    {
        return Label;
    }
}