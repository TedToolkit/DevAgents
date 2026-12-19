using CommunityToolkit.Mvvm.ComponentModel;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeIssue(int number, string title, string body) : ObservableObject
{
    public int Number { get; } = number;

    public string Title { get; } = title;

    public string Body { get; } = body;

    public string Author { get; init; } = "maintainer";

    public string Assignee { get; init; } = "maintainer";

    public string Label { get; init; } = "";

    public string Milestone { get; init; } = "";

    public PrototypeTaskDefinition? PreparedDefinition { get; init; }

    public string Reference
    {
        get
        {
            return $"#{Number}";
        }
    }

    public string SourceRevision
    {
        get
        {
            return $"Issue {Reference} · revision 1";
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelect), nameof(StatusLabel))]
    public partial bool MatchesPolicy { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelect), nameof(StatusLabel), nameof(HasTask))]
    public partial PrototypeTask? Task { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusLabel), nameof(CanSelect))]
    public partial string IntakeState { get; set; } = "Available";

    public bool HasTask
    {
        get
        {
            return Task is not null;
        }
    }

    public bool CanSelect
    {
        get
        {
            return MatchesPolicy && Task is null && IntakeState != "Preparing";
        }
    }

    public string StatusLabel
    {
        get
        {
            if (Task is not null)
            {
                return $"Task · {Task.State}";
            }

            return MatchesPolicy ? IntakeState : "Outside intake rules";
        }
    }
}