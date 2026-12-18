using System.Collections.ObjectModel;

using Avalonia.Media;

using CommunityToolkit.Mvvm.ComponentModel;

using Material.Icons;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeTask(int number, string title, string description) : ObservableObject
{
    public int Number { get; } = number;

    public string ProjectName { get; set; } = "";

    public string ProjectRemote { get; set; } = "";

    public string Reference
    {
        get
        {
            return $"#{Number}";
        }
    }

    [ObservableProperty]
    public partial string Title { get; set; } = title;

    [ObservableProperty]
    public partial string Description { get; set; } = description;

    [ObservableProperty]
    public partial string AcceptanceCriteria { get; set; } = "• Confirm the expected behavior.\n"
        + "• Verify the result with relevant evidence.";

    public string IssueAuthor { get; init; } = "maintainer";

    [ObservableProperty]
    public partial string IssueAnalysis { get; set; } = "Ready to investigate the issue when requested.";

    [ObservableProperty]
    public partial string CommentDraft { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateBrush))]
    [NotifyPropertyChangedFor(nameof(CanAcceptResult))]
    [NotifyPropertyChangedFor(nameof(CanChangeEligibility))]
    [NotifyPropertyChangedFor(nameof(CanRetry))]
    [NotifyPropertyChangedFor(nameof(CanCancel))]
    [NotifyPropertyChangedFor(nameof(StateIcon))]
    [NotifyPropertyChangedFor(nameof(StateTooltip))]
    public partial string State { get; set; } = "Backlog";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EligibilityIcon))]
    [NotifyPropertyChangedFor(nameof(EligibilityLabel))]
    public partial string Eligibility { get; set; } = "Needs approval";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Prerequisites))]
    public partial string Dependency { get; set; } = "None";

    public IReadOnlyList<string> Prerequisites
    {
        get
        {
            return Dependency == "None" ? [] : Dependency.Split('\n');
        }
    }

    [ObservableProperty]
    public partial string Agent { get; set; } = "Unassigned";

    public string Delivery { get; init; } = "Pending execution";

    public string Changes { get; init; } = "A change summary and verification results will appear here when a candidate is available.";

    public string Activity { get; init; } = "Issue recorded in the project backlog. No execution has started.";

    public IReadOnlyList<PrototypeWorkflowStep> PriorWorkflowSteps { get; set; } = [];

    public ObservableCollection<PrototypeMessage> Conversation { get; } = [];

    public bool CanAcceptResult
    {
        get
        {
            return State == "Review";
        }
    }

    public bool CanChangeEligibility
    {
        get
        {
            return State is not ("Completed" or "Canceled" or "Failed");
        }
    }

    public bool CanRetry
    {
        get
        {
            return State == "Failed";
        }
    }

    public bool CanCancel
    {
        get
        {
            return State is not ("Completed" or "Canceled");
        }
    }

    public IBrush StateBrush
    {
        get
        {
            return State switch
            {
                "Running" => Brushes.RoyalBlue,
                "Ready" => Brushes.SeaGreen,
                "Review" => Brushes.MediumPurple,
                "Blocked" => Brushes.DarkOrange,
                "Completed" => Brushes.SeaGreen,
                "Failed" => Brushes.IndianRed,
                _ => Brushes.SlateGray,
            };
        }
    }

    public MaterialIconKind StateIcon
    {
        get
        {
            return State switch
            {
                "Running" => MaterialIconKind.PlayCircleOutline,
                "Ready" => MaterialIconKind.CheckCircleOutline,
                "Review" => MaterialIconKind.ClipboardCheckOutline,
                "Blocked" => MaterialIconKind.LockOutline,
                "Completed" => MaterialIconKind.CheckCircle,
                "Failed" => MaterialIconKind.AlertCircleOutline,
                "Canceled" => MaterialIconKind.CloseCircleOutline,
                _ => MaterialIconKind.ClockOutline,
            };
        }
    }

    public string StateTooltip
    {
        get
        {
            return State switch
            {
                "Running" => "Agent execution is active.",
                "Ready" => "Eligible task with prerequisites satisfied.",
                "Review" => "A candidate or result is ready for assessment.",
                "Blocked" => "An authorization decision or prerequisite is outstanding.",
                "Completed" => "The configured completion conditions were satisfied.",
                "Failed" => "An execution attempt failed and can be retried with authorization.",
                "Canceled" => "Work was stopped and its history remains available.",
                _ => "Issue is recorded in the backlog and awaits preparation.",
            };
        }
    }

    public MaterialIconKind EligibilityIcon
    {
        get
        {
            return Eligibility == "Allowed" ? MaterialIconKind.CheckDecagramOutline : MaterialIconKind.LockOutline;
        }
    }

    public string EligibilityLabel
    {
        get
        {
            return Eligibility == "Allowed" ? "Allowed" : "Approval";
        }
    }
}