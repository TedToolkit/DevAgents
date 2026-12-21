// -----------------------------------------------------------------------
// <copyright file="PrototypeTask.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;

using Avalonia.Media;

using CommunityToolkit.Mvvm.ComponentModel;

using Material.Icons;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Desktop.Prototype.Models;

namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed partial class PrototypeTask(int number, string title, string description) : ObservableObject
{
    public int Number { get; } = number;

    public string ProjectName { get; set; } = "";

    public string ProjectRemote { get; set; } = "";

    public string Reference
    {
        get
        {
            return Number == 0 ? "" : new ProjectObjectReference(ProjectObjectKind.Task, Number).ToString();
        }
    }

    public string BranchName { get; init; } = "No branch yet";

    public string IssueLabel { get; init; } = "devagents";

    public string IssueMilestone { get; init; } = "";

    public string IssueAssignee { get; init; } = "maintainer";

    [ObservableProperty]
    public partial string Title { get; set; } = title;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Description), nameof(AcceptanceCriteria))]
    public partial PrototypeTaskDefinition Definition { get; set; } =
        PrototypeTaskDefinition.ForSample(description, $"Issue #{number} · revision 1");

    public ObservableCollection<PrototypeTaskIssueLink> SourceIssues { get; } = [];

    public string SourceIssueSummary
    {
        get
        {
            return string.Join(", ", SourceIssues.Select(link => link.Issue.Reference));
        }
    }

    public string Description
    {
        get
        {
            return Definition.Objective;
        }
    }

    public string AcceptanceCriteria
    {
        get
        {
            return string.Join('\n', Definition.AcceptanceCriteria.Select(criterion => $"• {criterion}"));
        }

        init
        {
            Definition = Definition with { AcceptanceCriteria = value.Split('\n').Select(line => line.TrimStart('•', ' ')).ToArray(), };
        }
    }

    public string IssueAuthor { get; init; } = "maintainer";

    public bool RequiresUxDesign { get; init; }

    public bool IsInvestigation { get; init; }

    [ObservableProperty]
    public partial string IssueAnalysis { get; set; } = "Ready to investigate the issue when requested.";

    [ObservableProperty]
    public partial string CommentDraft { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateBrush))]
    [NotifyPropertyChangedFor(nameof(IsAwaitingMerge))]
    [NotifyPropertyChangedFor(nameof(CanChangeDependencies))]
    [NotifyPropertyChangedFor(nameof(CanRetry))]
    [NotifyPropertyChangedFor(nameof(CanCancel))]
    [NotifyPropertyChangedFor(nameof(CanQueue), nameof(CanPause), nameof(QueueAction), nameof(ExecutionHint), nameof(WorktreeStatus))]
    [NotifyPropertyChangedFor(nameof(StateIcon))]
    [NotifyPropertyChangedFor(nameof(StateTooltip))]
    public partial string State { get; set; } = "Backlog";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Prerequisites), nameof(ExecutionHint))]
    public partial string Dependency { get; set; } = "None";

    public IReadOnlyList<string> Prerequisites
    {
        get
        {
            return Dependency == "None" ? [] : Dependency.Split('\n');
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExecutionHint))]
    public partial string Agent { get; set; } = "Unassigned";

    [ObservableProperty]
    public partial string Delivery { get; set; } = "Pending execution";

    public string NativeProposal { get; init; } = "";

    public IReadOnlyList<string> SampleMergeStates { get; } = ["Open", "Merged",];

    [ObservableProperty]
    public partial string SampleMergeState { get; set; } = "Open";

    [ObservableProperty]
    public partial string ObservedMergeState { get; set; } = "Open";

    [ObservableProperty]
    public partial string LastMergeCheck { get; set; } = "Not checked yet";

    public IReadOnlyList<string> DeliveryMethods { get; } = ["Use project default", "Pull / merge request", "Direct commit",];

    [ObservableProperty]
    public partial string DeliveryMethod { get; set; } = "Use project default";

    public IReadOnlyList<string> IntegrationModes { get; } = ["Use project policy", "Ask for approval", "Automatic",];

    [ObservableProperty]
    public partial string IntegrationMode { get; set; } = "Use project policy";

    public IReadOnlyList<string> AgentAllocationModes { get; } =
        ["Use project default", "Per task", "Per TDD slice", "Per role", "Per stage",];

    [ObservableProperty]
    public partial string AgentAllocation { get; set; } = "Use project default";

    public string Changes { get; init; } = "A change summary and verification results will appear here when a candidate is available.";

    public string Activity { get; init; } = "Issue recorded in the project backlog. No execution has started.";

    public IReadOnlyList<PrototypeWorkflowStep> PriorWorkflowSteps { get; set; } = [];

    public ObservableCollection<PrototypeMessage> Conversation { get; } = [];

    public bool IsAwaitingMerge
    {
        get
        {
            return State == "Awaiting merge";
        }
    }

    public bool CanChangeDependencies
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

    public bool CanQueue
    {
        get
        {
            return State is "Backlog" or "Paused";
        }
    }

    public bool CanPause
    {
        get
        {
            return State is "Ready" or "Running" or "Blocked" or "Review";
        }
    }

    public string QueueAction
    {
        get
        {
            return State == "Paused" ? "Resume" : "Queue task";
        }
    }

    public string WorktreeStatus
    {
        get
        {
            return State switch
            {
                "Completed" => "Worktree removed after confirmed delivery",
                "Running" or "Review" or "Awaiting merge" or "Failed" => "Isolated task worktree retained",
                "Paused" or "Canceled" => "Retain any existing worktree for recovery or cleanup",
                _ => "Worktree allocated when development starts",
            };
        }
    }

    public string ExecutionHint
    {
        get
        {
            return State switch
            {
                "Running" => $"{Agent} is working on this task.",
                "Review" => "Review and prepare delivery for integration.",
                "Awaiting merge" => "The reviewed proposal is waiting for merge. Status is checked every 30 seconds.",
                "Failed" => "Execution failed. Inspect the workflow before retrying.",
                "Completed" => "The required result has been accepted.",
                "Canceled" => "Execution was stopped. History is available.",
                "Paused" => "Paused by the owner. Resume when work should continue.",
                "Backlog" => "Queue this task when it is ready to be assigned.",
                _ when Dependency != "None" => $"Waiting for {string.Join(", ", Prerequisites)}.",
                "Ready" => "Queued for an available agent.",
                _ => StateTooltip,
            };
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
            return BrushFor(State);
        }
    }

    public static IBrush BrushFor(string state)
    {
        return state switch
        {
            "Running" => Brushes.RoyalBlue,
            "Ready" => Brushes.SeaGreen,
            "Review" or "Awaiting merge" => Brushes.MediumPurple,
            "Blocked" => Brushes.DarkOrange,
            "Paused" => Brushes.SlateGray,
            "Completed" => Brushes.SeaGreen,
            "Failed" => Brushes.IndianRed,
            _ => Brushes.SlateGray,
        };
    }

    public MaterialIconKind StateIcon
    {
        get
        {
            return IconFor(State);
        }
    }

    public static MaterialIconKind IconFor(string state)
    {
        return state switch
        {
            "Running" => MaterialIconKind.PlayCircleOutline,
            "Ready" => MaterialIconKind.CheckCircleOutline,
            "Review" => MaterialIconKind.ClipboardCheckOutline,
            "Awaiting merge" => MaterialIconKind.SourceMerge,
            "Blocked" => MaterialIconKind.LockOutline,
            "Paused" => MaterialIconKind.PauseCircleOutline,
            "Completed" => MaterialIconKind.CheckCircle,
            "Failed" => MaterialIconKind.AlertCircleOutline,
            "Canceled" => MaterialIconKind.CloseCircleOutline,
            _ => MaterialIconKind.ClockOutline,
        };
    }

    public string StateTooltip
    {
        get
        {
            return State switch
            {
                "Running" => "Agent execution is active.",
                "Ready" => "Queued task with prerequisites satisfied.",
                "Review" => "A candidate or result is ready for assessment.",
                "Awaiting merge" => "Waiting for confirmation that the proposal was merged into the target branch.",
                "Blocked" => "A prerequisite, input or project policy decision is outstanding.",
                "Paused" => "The owner has paused the task.",
                "Completed" => "The required result is verified. Development changes are integrated.",
                "Failed" => "An execution attempt failed and can be retried with authorization.",
                "Canceled" => "Work was stopped and its history remains available.",
                _ => "Issue is recorded in the backlog and awaits preparation.",
            };
        }
    }
}