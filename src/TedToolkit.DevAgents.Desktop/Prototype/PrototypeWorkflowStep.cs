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
                "Design" => MaterialIconKind.PencilOutline,
                "Red · Tests" => MaterialIconKind.TestTube,
                "Green · Code" => MaterialIconKind.CodeBraces,
                "Refactor" => MaterialIconKind.CodeBraces,
                "Verify" => MaterialIconKind.CheckDecagramOutline,
                "Review" => MaterialIconKind.ClipboardCheckOutline,
                "Deliver" => MaterialIconKind.SourcePull,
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
                "Completed" or "Red proven" => Brushes.SeaGreen,
                "Running" => Brushes.RoyalBlue,
                "Ready for owner" => Brushes.MediumPurple,
                "Changes requested" => Brushes.DarkOrange,
                "Failed" => Brushes.IndianRed,
                "Blocked" => Brushes.DarkOrange,
                "Paused" => Brushes.SlateGray,
                _ => Brushes.SlateGray,
            };
        }
    }
}