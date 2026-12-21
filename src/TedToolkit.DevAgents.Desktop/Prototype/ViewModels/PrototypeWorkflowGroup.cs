// -----------------------------------------------------------------------
// <copyright file="PrototypeWorkflowGroup.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using TedToolkit.DevAgents.Desktop.Prototype.Models;

namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed partial class PrototypeWorkflowGroup(string title, IReadOnlyList<PrototypeWorkflowCard> cards) : ObservableObject
{
    public string Title { get; } = title;

    public IReadOnlyList<PrototypeWorkflowCard> Cards { get; } = cards;

    public IRelayCommand? Select { get; set; }

    public bool StartsSlices { get; set; }

    public bool IsSlice
    {
        get
        {
            return Cards.Count > 0 && Cards[0].Step.Slice > 0;
        }
    }

    public Thickness Indent
    {
        get
        {
            return new(IsSlice ? 18 : 0, 0, 0, 8);
        }
    }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public string Overview
    {
        get
        {
            var count = Cards.Count == 1 ? "1 stage" : $"{Cards.Count} stages";
            var state = Cards.Select(card => card.Step.State).FirstOrDefault(value =>
                value is "Failed" or "Blocked" or "Changes requested" or "Waiting for merge" or "Ready for owner"
                    or "Running" or "Waiting" or "Paused" or "Canceled");
            return $"{count} · {state ?? "Complete"}";
        }
    }

    public string Agents
    {
        get
        {
            var ids = Cards.Select(card => card.Step.AgentId).Where(id => id.Length > 0).Distinct().ToArray();
            return ids.Length == 0 ? "Harness only" : $"Agents: {string.Join(", ", ids)}";
        }
    }

    public static IReadOnlyList<PrototypeWorkflowGroup> Create(
        IReadOnlyList<PrototypeWorkflowStep> steps, Action<PrototypeWorkflowStep> select, Action<PrototypeWorkflowGroup> selectGroup)
    {
        var groups = new List<PrototypeWorkflowGroup>();
        var currentTitle = "";
        var current = new List<PrototypeWorkflowCard>();
        foreach (var step in steps)
        {
            var title = GetTitle(step);
            if (title != currentTitle && current.Count > 0)
            {
                groups.Add(new(currentTitle, current));
                current = [];
            }

            currentTitle = title;
            current.Add(new(step, select));
        }

        if (current.Count > 0)
        {
            groups.Add(new(currentTitle, current));
        }

        for (var index = 0; index < groups.Count; index++)
        {
            var group = groups[index];
            group.StartsSlices = group.IsSlice && (index == 0 || !groups[index - 1].IsSlice);
            group.Select = new RelayCommand(() => selectGroup(group));
        }

        return groups;
    }

    private static string GetTitle(PrototypeWorkflowStep step)
    {
        if (step.Slice > 0)
        {
            return $"{step.IterationLabel} · TDD";
        }

        return step.Stage switch
        {
            "Plan" or "Design" or "Acceptance · Red" => "Plan & acceptance",
            "Issue proposal" or "Issue link" or "Wait" => "Issue coordination",
            "Discover" or "Investigate" or "Triage" => "Investigation",
            "Cancel" or "Pause" or "Resume" => "Task control",
            "Merge" or "Deliver" => "Delivery & integration",
            "Candidate snapshot" or "Candidate checks" => "Candidate & evidence",
            "Publish review" or "Review decision" => "Publication",
            _ => "Verification & review",
        };
    }
}