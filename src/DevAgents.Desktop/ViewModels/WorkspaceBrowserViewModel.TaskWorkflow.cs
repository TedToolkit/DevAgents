// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.TaskWorkflow.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWorkflowGroups))]
    public partial IReadOnlyList<TaskWorkflowGroup> WorkflowGroups { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWorkflowHistory))]
    public partial IReadOnlyList<TaskWorkflowRevision> WorkflowHistory { get; set; } = [];

    [ObservableProperty]
    public partial TaskWorkflowRevision? ViewedWorkflow { get; set; }

    public bool HasWorkflowHistory
    {
        get
        {
            return WorkflowHistory.Count > 1;
        }
    }

    [ObservableProperty]
    public partial TaskWorkflowStageItem? SelectedWorkflowStage { get; set; }

    public bool HasWorkflowGroups
    {
        get
        {
            return WorkflowGroups.Count > 0;
        }
    }

    private void RefreshWorkflowPresentation()
    {
        var definition = ViewedTaskDefinition;
        var history = SelectedTask?.Task.WorkflowRevisions?.Where(item => item.DefinitionRevision == definition?.Revision).ToArray()
            ?? Array.Empty<TaskWorkflowRevision>();
        var previous = ViewedWorkflow;
        var wasLatest = previous is null || (WorkflowHistory.Count > 0 && ReferenceEquals(previous, WorkflowHistory[^1]));
        WorkflowHistory = history;
        var latest = history.Length > 0 ? history[^1] : null;
        ViewedWorkflow = wasLatest ? latest : history.FirstOrDefault(item => item.Revision == previous!.Revision) ?? latest;
        BuildWorkflowGroups(ViewedWorkflow);
    }

    [RelayCommand]
    private void ViewWorkflowRevision(TaskWorkflowRevision workflow)
    {
        if (!WorkflowHistory.Contains(workflow))
        {
            return;
        }

        ViewedWorkflow = workflow;
        BuildWorkflowGroups(workflow);
    }

    private void BuildWorkflowGroups(TaskWorkflowRevision? workflow)
    {
        if (workflow is null)
        {
            WorkflowGroups = [];
            SelectedWorkflowStage = null;
            return;
        }

        var groups = new List<TaskWorkflowGroup>();
        var before = workflow.Stages.TakeWhile(stage => stage.Kind is not
            (TaskWorkflowStageKind.Verification or TaskWorkflowStageKind.Review or TaskWorkflowStageKind.Delivery)).ToArray();
        if (before.Length > 0)
        {
            groups.Add(new(Localization.Tasks.PlanningStages, null, before.Select(stage => new TaskWorkflowStageItem(stage)).ToArray()));
        }

        groups.AddRange(workflow.Slices.Select(slice =>
            new TaskWorkflowGroup(slice.Title, slice.Objective, slice.Stages.Select(stage => new TaskWorkflowStageItem(stage)).ToArray())));

        var after = workflow.Stages.Skip(before.Length).ToArray();
        if (after.Length > 0)
        {
            groups.Add(new(Localization.Tasks.VerificationStages, null, after.Select(stage => new TaskWorkflowStageItem(stage)).ToArray()));
        }

        var selectedId = SelectedWorkflowStage?.Stage.Id;
        WorkflowGroups = groups;
        var stages = groups.SelectMany(item => item.Stages).ToArray();
        SelectedWorkflowStage = stages.FirstOrDefault(item => item.Stage.Id == selectedId) ?? stages.FirstOrDefault();
    }

    partial void OnSelectedWorkflowStageChanged(TaskWorkflowStageItem? oldValue, TaskWorkflowStageItem? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsSelected = false;
        }

        if (newValue is not null)
        {
            newValue.IsSelected = true;
        }
    }

    [RelayCommand]
    private void SelectWorkflowStage(TaskWorkflowStageItem stage)
    {
        SelectedWorkflowStage = stage;
    }
}