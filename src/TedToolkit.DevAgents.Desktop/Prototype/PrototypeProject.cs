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
    public partial string AutoQueueLabel { get; set; } = "";

    [ObservableProperty]
    public partial int MaxAgents { get; set; } = 2;

    public IReadOnlyList<string> DeliveryMethods { get; } = ["Pull / merge request", "Direct commit",];

    [ObservableProperty]
    public partial string DeliveryMethod { get; set; } = "Pull / merge request";

    public PrototypeCapability IssueAnalysis { get; } = new("Read and analyze issues", "Automatic");

    public PrototypeCapability Implementation { get; } = new("Implement, test and review", "Automatic");

    public PrototypeCapability DraftDelivery { get; } = new("Create or update draft PR/MR", "Automatic");

    public PrototypeCapability IssuePublication { get; } = new("Publish or update issues", "Ask for approval");

    public PrototypeCapability Comments { get; } = new("Publish issue comments", "Ask for approval");

    public PrototypeCapability Integration { get; } = new("Direct commit or merge PR/MR", "Ask for approval");

    public PrototypeCapability IssueClosure { get; } = new("Close issues", "Ask for approval");

    public PrototypeCapability ScheduledDiscovery { get; } = new("Scheduled discovery", "Disabled");

    public IReadOnlyList<PrototypeCapability> Capabilities
    {
        get
        {
            return [IssueAnalysis, Implementation, DraftDelivery, IssuePublication, Comments, Integration,
                IssueClosure, ScheduledDiscovery,];
        }
    }

    [ObservableProperty]
    public partial bool IncludeArchitecture { get; set; } = true;

    [ObservableProperty]
    public partial bool IncludePrinciples { get; set; } = true;

    [ObservableProperty]
    public partial bool IncludeContributing { get; set; } = true;
}