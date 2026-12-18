using Avalonia.Media;

using Material.Icons;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeWorkflowStep(
    string Stage, string Agent, string State, string Summary, string Detail, IReadOnlyList<PrototypeFinding> Findings, int Iteration = 0)
{
    public string IterationLabel
    {
        get
        {
            return Iteration > 0 ? $"Round {Iteration}" : "";
        }
    }

    public MaterialIconKind Icon
    {
        get
        {
            return Stage switch
            {
                "Plan" => MaterialIconKind.FileDocumentOutline,
                "Implement" => MaterialIconKind.CodeBraces,
                "Verify" => MaterialIconKind.CheckDecagramOutline,
                "Review" => MaterialIconKind.ClipboardCheckOutline,
                "Discover" => MaterialIconKind.Magnify,
                _ => MaterialIconKind.ClockOutline,
            };
        }
    }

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
                "Ready for owner" => Brushes.MediumPurple,
                "Changes requested" => Brushes.DarkOrange,
                "Failed" => Brushes.IndianRed,
                "Blocked" => Brushes.DarkOrange,
                _ => Brushes.SlateGray,
            };
        }
    }
}