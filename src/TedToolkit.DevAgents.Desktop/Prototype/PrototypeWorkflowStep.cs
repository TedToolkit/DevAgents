using Avalonia.Media;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeWorkflowStep(
    string Stage, string Agent, string State, string Summary, string Detail, IReadOnlyList<PrototypeFinding> Findings)
{
    public bool HasFindings
    {
        get
        {
            return Findings.Count > 0;
        }
    }

    public IBrush StateBrush
    {
        get
        {
            return State switch
            {
                "Completed" => Brushes.SeaGreen,
                "Running" => Brushes.RoyalBlue,
                "Needs review" => Brushes.MediumPurple,
                "Blocked" => Brushes.DarkOrange,
                _ => Brushes.SlateGray,
            };
        }
    }
}