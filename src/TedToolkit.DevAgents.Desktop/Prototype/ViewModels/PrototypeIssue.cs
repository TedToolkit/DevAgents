// -----------------------------------------------------------------------
// <copyright file="PrototypeIssue.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;

using TedToolkit.DevAgents.Desktop.Prototype.Models;

namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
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

    /// <summary>
    /// Illustrative Planner grouping for the prototype fixtures.
    /// </summary>
    public string PreparationGroup { get; init; } = "";

    public IReadOnlyList<PrototypeTaskDefinition> SplitDefinitions { get; init; } = [];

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

    public ObservableCollection<PrototypeTaskIssueLink> TaskLinks { get; } = [];

    public void Link(PrototypeTask task, string coverage)
    {
        var link = new PrototypeTaskIssueLink(task, this, coverage, SourceRevision);
        TaskLinks.Add(link);
        task.SourceIssues.Add(link);
        task.PropertyChanged += (_, _) => OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(HasTask));
        OnPropertyChanged(nameof(CanSelect));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusLabel), nameof(CanSelect))]
    public partial string IntakeState { get; set; } = "Available";

    public bool HasTask
    {
        get
        {
            return TaskLinks.Count > 0;
        }
    }

    public bool CanSelect
    {
        get
        {
            return MatchesPolicy && !HasTask && IntakeState != "Preparing";
        }
    }

    public string StatusLabel
    {
        get
        {
            if (HasTask)
            {
                var complete = TaskLinks.Count(link => link.Task.State == "Completed");
                return $"{complete}/{TaskLinks.Count} Tasks complete";
            }

            return MatchesPolicy ? IntakeState : "Outside intake rules";
        }
    }
}