using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeCodeReview(
    string reference, string title, string author, string source, string target) : ObservableObject
{
    public string Reference { get; } = reference;

    public string Title { get; } = title;

    public string Author { get; } = author;

    public string SourceBranch { get; } = source;

    public string TargetBranch { get; } = target;

    public string CandidateRevision { get; init; } = "Sample revision · current candidate";

    public string ProjectName { get; set; } = "";

    public string ProjectRemote { get; set; } = "";

    [ObservableProperty]
    public partial string State { get; set; } = "Requested";

    [ObservableProperty]
    public partial string Summary { get; set; } = "Review the exact native candidate against repository requirements.";

    [ObservableProperty]
    public partial string ReviewerProfile { get; set; } = "PR/MR Reviewer · inherited profile";

    [ObservableProperty]
    public partial string Verdict { get; set; } = "Pending review";

    public ObservableCollection<PrototypeFinding> Findings { get; } = [];

    public ObservableCollection<PrototypeMessage> Conversation { get; } = [];
}