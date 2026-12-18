using Avalonia.Media;

using Material.Icons;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeWorkflowStep(
    string Stage, string Agent, string State, string Summary, string Detail, IReadOnlyList<PrototypeFinding> Findings, int Iteration = 0,
    int Slice = 0, string AgentId = "")
{
    public string IterationLabel
    {
        get
        {
            if (Slice > 0)
            {
                return Iteration > 1 ? $"Slice {Slice} · Round {Iteration}" : $"Slice {Slice}";
            }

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
                "Acceptance · Red" or "Unit · Red" => MaterialIconKind.TestTube,
                "Green · Code" => MaterialIconKind.CodeBraces,
                "Refactor" => MaterialIconKind.CodeBraces,
                "Verify" or "Acceptance · Verify" => MaterialIconKind.CheckDecagramOutline,
                "Review" => MaterialIconKind.ClipboardCheckOutline,
                "Deliver" => MaterialIconKind.SourcePull,
                "Merge" => MaterialIconKind.SourceMerge,
                "Issue proposal" or "Issue link" => MaterialIconKind.LinkVariant,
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

    public string ActorLabel
    {
        get
        {
            if (AgentId.Length > 0)
            {
                return $"{AgentId} · {Agent}";
            }

            return Agent == "Verifier" ? "Harness · Verification" : Agent;
        }
    }

    public bool HasCheckpoint
    {
        get
        {
            return State == "Red proven" || (State == "Completed" && Stage is "Green · Code" or "Refactor");
        }
    }

    public string Checkpoint
    {
        get
        {
            return string.IsNullOrEmpty(IterationLabel) ? $"Git checkpoint · {Stage}" : $"Git checkpoint · {Stage} · {IterationLabel}";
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
                "Ready for owner" or "Waiting for merge" => Brushes.MediumPurple,
                "Changes requested" => Brushes.DarkOrange,
                "Failed" => Brushes.IndianRed,
                "Blocked" => Brushes.DarkOrange,
                "Paused" => Brushes.SlateGray,
                _ => Brushes.SlateGray,
            };
        }
    }
}