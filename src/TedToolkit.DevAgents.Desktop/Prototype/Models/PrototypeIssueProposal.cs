namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed record PrototypeIssueProposal(string Title, string Description, string Label, string Milestone, string Assignee)
{
    public bool Published { get; set; }
}