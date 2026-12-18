using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeProject(string name, string remote, string platform, string branch) : ObservableObject
{
    public string Name { get; } = name;

    public string Remote { get; } = remote;

    public string Platform { get; } = platform;

    public string Branch { get; } = branch;

    public ObservableCollection<PrototypeTask> Tasks { get; } = [];

    public ObservableCollection<PrototypeMessage> Conversation { get; } = [];

    public PrototypeGuidance Guidance { get; } = new();

    [ObservableProperty]
    public partial string EligibleLabel { get; set; } = "agent-ready";

    [ObservableProperty]
    public partial bool AllowDiscovery { get; set; } = true;

    [ObservableProperty]
    public partial bool AllowComments { get; set; } = true;

    [ObservableProperty]
    public partial bool AllowIssueAnalysis { get; set; } = true;

    [ObservableProperty]
    public partial bool AllowIssueCreation { get; set; } = true;

    [ObservableProperty]
    public partial bool AllowImplementation { get; set; } = true;

    [ObservableProperty]
    public partial bool AllowPublication { get; set; } = true;

    [ObservableProperty]
    public partial bool IncludeArchitecture { get; set; } = true;

    [ObservableProperty]
    public partial bool IncludePrinciples { get; set; } = true;

    [ObservableProperty]
    public partial bool IncludeContributing { get; set; } = true;
}