namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeIssueProposal(string Title, string Description, string Label, string Milestone, string Assignee)
{
    public bool Published { get; set; }
}