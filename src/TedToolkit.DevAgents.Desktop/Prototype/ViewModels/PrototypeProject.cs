// -----------------------------------------------------------------------
// <copyright file="PrototypeProject.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;

using TedToolkit.DevAgents.Desktop.Prototype.Models;
using TedToolkit.DevAgents.Desktop.Prototype.Services;

namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed partial class PrototypeProject(string name, string remote, string platform, string branch) : ObservableObject
{
    public string Name { get; } = name;

    public string Remote { get; } = remote;

    public string Platform { get; } = platform;

    public string Branch { get; } = branch;

    public string Visibility { get; init; } = "Unknown";

    public ObservableCollection<PrototypeTask> Tasks { get; } = [];

    public ObservableCollection<PrototypeIssue> Issues { get; } = [];

    public ObservableCollection<PrototypeCodeReview> Reviews { get; } = [];

    public ObservableCollection<PrototypeMessage> Conversation { get; } = [];

    public PrototypeGuidance Guidance { get; } = new();

    public PrototypeProjectSetup Setup { get; } = new();

    [ObservableProperty]
    public partial string AutoQueueLabel { get; set; } = "";

    [ObservableProperty]
    public partial bool AutoPrepareIssues { get; set; }

    [ObservableProperty]
    public partial string TaskLabel { get; set; } = "";

    [ObservableProperty]
    public partial string TaskMilestone { get; set; } = "";

    [ObservableProperty]
    public partial string TaskAssignee { get; set; } = "@me";

    public string ResolvedTaskAssignee
    {
        get
        {
            return TaskAssignee == "@me" ? "maintainer" : TaskAssignee;
        }
    }

    public int PublishedIssueNumber { get; set; }

    [ObservableProperty]
    public partial int MaxAgents { get; set; } = 2;

    public IReadOnlyList<string> RuntimeOptions { get; } = ["Use application default", "Codex", "Claude Code", "Antigravity",];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModelOptions))]
    public partial string Runtime { get; set; } = "Use application default";

    public IReadOnlyList<string> ModelOptions
    {
        get
        {
            return PrototypeModelCatalog.ForRuntime(Runtime);
        }
    }

    [ObservableProperty]
    public partial string Model { get; set; } = "Inherit model";

    partial void OnRuntimeChanged(string value)
    {
        Model = ModelOptions[0];
    }

    public IReadOnlyList<PrototypeRoleRuntime> RoleRuntimes { get; } = PrototypeRoleRuntime.CreateProfiles("Use project default");

    public IReadOnlyList<string> AgentAllocationModes { get; } =
        ["Use workspace default", "Per task", "Per TDD slice", "Per role", "Per stage",];

    [ObservableProperty]
    public partial string AgentAllocation { get; set; } = "Use workspace default";

    [ObservableProperty]
    public partial bool IndependentReviewer { get; set; } = true;

    [ObservableProperty]
    public partial bool QualityAuditEnabled { get; set; }

    [ObservableProperty]
    public partial int AuditAfterIntegrations { get; set; } = 5;

    [ObservableProperty]
    public partial int AuditIntervalDays { get; set; } = 7;

    [ObservableProperty]
    public partial bool QueueAuditIssues { get; set; }

    [ObservableProperty]
    public partial bool RecurringDigest { get; set; }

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

    public PrototypeCapability IncomingReview { get; } = new("Analyze incoming PR/MR", "Automatic");

    public PrototypeCapability ReviewPublication { get; } = new("Publish code reviews", "Ask for approval");

    public IReadOnlyList<PrototypeCapability> Capabilities
    {
        get
        {
            return [IssueAnalysis, Implementation, DraftDelivery, IssuePublication, Comments, Integration,
                IssueClosure, IncomingReview, ReviewPublication,];
        }
    }
}