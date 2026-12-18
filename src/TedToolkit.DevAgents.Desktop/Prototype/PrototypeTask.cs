using System.Collections.ObjectModel;

using Avalonia.Media;

using CommunityToolkit.Mvvm.ComponentModel;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeTask(int number, string title, string objective) : ObservableObject
{
    public int Number { get; } = number;

    public string ProjectName { get; set; } = "";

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
    public partial string Objective { get; set; } = objective;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateBrush))]
    [NotifyPropertyChangedFor(nameof(CanAcceptResult))]
    public partial string State { get; set; } = "Backlog";

    [ObservableProperty]
    public partial string Eligibility { get; set; } = "Needs approval";

    [ObservableProperty]
    public partial string Dependency { get; set; } = "None";

    [ObservableProperty]
    public partial string Agent { get; set; } = "Unassigned";

    public string Delivery { get; init; } = "Pending execution";

    public string Changes { get; init; } = "A change summary and verification results will appear here when a candidate is available.";

    public string Activity { get; init; } = "Issue recorded in the project backlog. No execution has started.";

    public ObservableCollection<PrototypeMessage> Conversation { get; } = [];

    public bool CanAcceptResult
    {
        get
        {
            return State == "Review";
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
                _ => Brushes.SlateGray,
            };
        }
    }
}