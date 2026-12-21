// -----------------------------------------------------------------------
// <copyright file="PrototypeCodeReview.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;

using Avalonia.Media;

using CommunityToolkit.Mvvm.ComponentModel;

using Material.Icons;

using TedToolkit.DevAgents.Desktop.Prototype.Models;

namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed partial class PrototypeCodeReview(
    string reference, string title, string author, string source, string target) : ObservableObject
{
    public string Reference { get; } = reference;

    public string Title { get; } = title;

    public string Author { get; } = author;

    public string SourceBranch { get; } = source;

    public string TargetBranch { get; } = target;

    public string CandidateRevision { get; init; } = "Sample revision · current candidate";

    public string Description { get; init; } = "Assess the proposed change and its evidence against repository requirements.";

    public string ChangedFiles { get; init; } = "Provider diff and check evidence are represented by the prototype candidate.";

    public string ProjectName { get; set; } = "";

    public string ProjectRemote { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateIcon), nameof(StateBrush), nameof(StateTooltip), nameof(CanReview), nameof(HasFindings))]
    public partial string State { get; set; } = "Requested";

    [ObservableProperty]
    public partial string Summary { get; set; } = "Review the exact native candidate against repository requirements.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReviewerProfile))]
    public partial string Runtime { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReviewerProfile))]
    public partial string Model { get; set; } = "";

    public string ReviewerProfile
    {
        get
        {
            return Runtime.Length == 0 ? "PR/MR Reviewer · inherited profile" : $"PR/MR Reviewer · {Runtime} · {Model}";
        }
    }

    [ObservableProperty]
    public partial string Verdict { get; set; } = "Pending review";

    public ObservableCollection<PrototypeFinding> Findings { get; } = [];

    public ObservableCollection<PrototypeMessage> Conversation { get; } = [];

    public bool HasFindings
    {
        get
        {
            return Findings.Count > 0;
        }
    }

    public bool CanReview
    {
        get
        {
            return State is "Requested" or "Failed";
        }
    }

    public MaterialIconKind StateIcon
    {
        get
        {
            return State switch
            {
                "Reviewing" => MaterialIconKind.PlayCircleOutline,
                "Review ready" => MaterialIconKind.ClipboardCheckOutline,
                "Review published" => MaterialIconKind.CheckCircle,
                "Failed" => MaterialIconKind.AlertCircleOutline,
                _ => MaterialIconKind.ClockOutline,
            };
        }
    }

    public IBrush StateBrush
    {
        get
        {
            return State switch
            {
                "Reviewing" => Brushes.RoyalBlue,
                "Review ready" => Brushes.MediumPurple,
                "Review published" => Brushes.SeaGreen,
                "Failed" => Brushes.IndianRed,
                _ => Brushes.SlateGray,
            };
        }
    }

    public string StateTooltip
    {
        get
        {
            return State switch
            {
                "Reviewing" => "The PR/MR Reviewer is assessing the current candidate.",
                "Review ready" => "The report and findings are ready for publication according to project policy.",
                "Review published" => "The review was published for this candidate revision.",
                "Failed" => "Review execution failed and can be retried.",
                _ => "The review is waiting to be requested.",
            };
        }
    }
}