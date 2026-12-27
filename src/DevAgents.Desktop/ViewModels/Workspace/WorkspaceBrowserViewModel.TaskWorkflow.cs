// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.TaskWorkflow.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    public IReadOnlyList<TaskWorkflowGroup> WorkflowGroups
    {
        get
        {
            return Workflow.WorkflowGroups;
        }

        set
        {
            Workflow.WorkflowGroups = value;
        }
    }

    public IReadOnlyList<TaskWorkflowRevision> WorkflowHistory
    {
        get
        {
            return Workflow.WorkflowHistory;
        }
    }

    public TaskWorkflowRevision? ViewedWorkflow
    {
        get
        {
            return Workflow.ViewedWorkflow;
        }

        set
        {
            Workflow.ViewedWorkflow = value;
        }
    }

    public TaskWorkflowProfile? ActiveWorkflowProfile
    {
        get
        {
            return Workflow.ActiveWorkflowProfile;
        }
    }

    public bool HasWorkflowHistory
    {
        get
        {
            return Workflow.HasWorkflowHistory;
        }
    }

    public TaskWorkflowStageItem? SelectedWorkflowStage
    {
        get
        {
            return Workflow.SelectedWorkflowStage;
        }

        set
        {
            Workflow.SelectedWorkflowStage = value;
        }
    }

    public TaskWorkflowGroup? SelectedWorkflowGroup
    {
        get
        {
            return Workflow.SelectedWorkflowGroup;
        }

        set
        {
            Workflow.SelectedWorkflowGroup = value;
        }
    }

    public bool HasWorkflowGroups
    {
        get
        {
            return Workflow.HasWorkflowGroups;
        }
    }

    public IRelayCommand<TaskWorkflowRevision> ViewWorkflowRevisionCommand
    {
        get
        {
            return Workflow.ViewWorkflowRevisionCommand;
        }
    }

    public IRelayCommand<TaskWorkflowGroup> SelectWorkflowGroupCommand
    {
        get
        {
            return Workflow.SelectWorkflowGroupCommand;
        }
    }

    public IRelayCommand<TaskWorkflowStageItem> SelectWorkflowStageCommand
    {
        get
        {
            return Workflow.SelectWorkflowStageCommand;
        }
    }

    private void RefreshWorkflowPresentation()
    {
        Workflow.RefreshPresentation();
    }

    internal void StopWorkflowDurationTimer()
    {
        Workflow.StopDurationTimer();
    }
}