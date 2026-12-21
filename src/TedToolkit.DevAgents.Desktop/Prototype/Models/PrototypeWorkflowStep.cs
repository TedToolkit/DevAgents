// -----------------------------------------------------------------------
// <copyright file="PrototypeWorkflowStep.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using Material.Icons;

namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed record PrototypeWorkflowStep(
    string Stage, string Agent, string State, string Summary, string Detail, IReadOnlyList<PrototypeFinding> Findings, int Iteration = 0,
    int Slice = 0, string AgentId = "", string Runtime = "", string Model = "")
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
                "Acceptance · Verify" => MaterialIconKind.CheckDecagramOutline,
                "Review" => MaterialIconKind.ClipboardCheckOutline,
                "Deliver" or "Candidate snapshot" => MaterialIconKind.SourcePull,
                "Candidate checks" => MaterialIconKind.CheckDecagramOutline,
                "Publish review" or "Review decision" => MaterialIconKind.ClipboardCheckOutline,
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

            return Agent;
        }
    }

    public bool HasRuntime
    {
        get
        {
            return Runtime.Length > 0;
        }
    }

    public string ActorKind
    {
        get
        {
            return Agent switch
            {
                "Coordinator" => "Harness",
                "Owner" => "Human",
                _ => "Agent",
            };
        }
    }

    public IBrush ActorBrush
    {
        get
        {
            return ActorKind switch
            {
                "Harness" => Brushes.DarkSlateGray,
                "Human" => Brushes.SlateGray,
                _ => Brushes.RoyalBlue,
            };
        }
    }

    public bool HasHarnessEvidence
    {
        get
        {
            return Stage is "Acceptance · Red" or "Unit · Red" or "Green · Code" or "Refactor" or "Acceptance · Verify"
                   && State is "Red proven" or "Completed" or "Failed";
        }
    }

    public string HarnessEvidence
    {
        get
        {
            return State switch
            {
                "Failed" => "Harness · check failed",
                "Red proven" => "Harness · expected failure observed",
                _ => "Harness · candidate checks passed",
            };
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