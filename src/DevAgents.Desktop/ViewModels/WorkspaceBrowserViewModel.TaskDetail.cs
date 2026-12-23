// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.TaskDetail.cs" company="TedToolkit">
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
    [NotifyPropertyChangedFor(nameof(ShowProjectOverview))]
    public partial bool IsTaskDetailOpen { get; set; }

    [ObservableProperty]
    public partial int TaskDetailTab { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TaskDetailSources))]
    [NotifyPropertyChangedFor(nameof(TaskDetailDependencies), nameof(HasTaskDetailDependencies), nameof(TaskDetailAcceptance),
        nameof(IsViewingHistoricalDefinition))]
    public partial TaskDefinition? ViewedTaskDefinition { get; set; }

    public bool HasDefinitionHistory
    {
        get
        {
            return SelectedTask?.Task.Revisions.Count > 1;
        }
    }

    public bool IsViewingHistoricalDefinition
    {
        get
        {
            return ViewedTaskDefinition is { } viewed && viewed.Revision != SelectedTask?.Task.Current.Revision;
        }
    }

    public IReadOnlyList<TaskDetailDependencyItem> TaskDetailDependencies
    {
        get
        {
            return ViewedTaskDefinition?.Prerequisites.Select(item => new TaskDetailDependencyItem(item,
                ProjectTasks.FirstOrDefault(task => task.Task.Id == item.TaskId)?.Task)).ToArray()
                ?? Array.Empty<TaskDetailDependencyItem>();
        }
    }

    public bool HasTaskDetailDependencies
    {
        get
        {
            return ViewedTaskDefinition?.Prerequisites.Count > 0;
        }
    }

    public IReadOnlyList<TaskAcceptanceItem> TaskDetailAcceptance
    {
        get
        {
            if (ViewedTaskDefinition is not { } definition)
            {
                return [];
            }

            var sources = TaskDetailSources;
            return definition.AcceptanceCriteria.Select(criterion => new TaskAcceptanceItem(criterion,
                sources.SelectMany(source => source.Coverage.Where(coverage => coverage.Criteria.Any(item => item.Id == criterion.Id))
                    .Select(coverage => new TaskAcceptanceSourceItem(source, coverage.Requirement))).ToArray())).ToArray();
        }
    }

    public bool ShowProjectOverview
    {
        get
        {
            return !IsIssueDetailOpen && !IsTaskDetailOpen;
        }
    }

    public string TaskDetailReference
    {
        get
        {
            return SelectedTask?.Task.Reference ?? "";
        }
    }

    public IReadOnlyList<TaskPreparationItem> TaskPreparationHistory
    {
        get
        {
            return SelectedTask is { } task ? PreparationRequests.Where(item => item.Request.TaskIds.Contains(task.Task.Id)).ToArray() : [];
        }
    }

    public IReadOnlyList<TaskDetailSourceItem> TaskDetailSources
    {
        get
        {
            return ViewedTaskDefinition is { } definition ? definition.Sources.Select(source => new TaskDetailSourceItem(source,
                _issueSnapshots.GetValueOrDefault(source.Source), _requirementInventories.GetValueOrDefault(source.Source), definition,
                ManagedIssues.FirstOrDefault(issue => issue.Source.Issue.Id == source.Source.IssueId)))
                .ToArray() : [];
        }
    }

    partial void OnSelectedTaskChanged(TaskOverview? oldValue, TaskOverview? newValue)
    {
        if (IsRestoringTaskSelection && newValue is null)
        {
            return;
        }

        if (newValue is null)
        {
            IsTaskDetailOpen = false;
            ViewedTaskDefinition = null;
            return;
        }

        if (IsRestoringTaskSelection)
        {
            var revision = ViewedTaskDefinition?.Revision;
            ViewedTaskDefinition = revision == oldValue?.Task.Current.Revision ? newValue.Task.Current
                : newValue.Task.Revisions.FirstOrDefault(item => item.Revision == revision) ?? newValue.Task.Current;
            return;
        }

        if (SelectedProjectTab == 1)
        {
            ShowTaskDetail(newValue);
        }
    }

    [RelayCommand]
    internal void OpenTaskDetail(TaskOverview task)
    {
        if (IsIssueDetailOpen)
        {
            ResetIssueDetail();
        }

        SelectedProjectTab = 1;
        if (ReferenceEquals(SelectedTask, task))
        {
            ShowTaskDetail(task);
        }
        else
        {
            SelectedTask = task;
        }
    }

    private void ShowTaskDetail(TaskOverview task)
    {
        ResetIssueDetail();
        IsTaskDetailOpen = false;
        TaskDetailTab = 0;
        ViewedTaskDefinition = task.Task.Current;
        IsTaskDetailOpen = true;
        RecordNavigation();
    }

    [RelayCommand]
    private void CloseTaskDetail()
    {
        ResetTaskDetail();
        RecordNavigation();
    }

    private void ResetTaskDetail()
    {
        IsTaskDetailOpen = false;
        SelectedTask = null;
        ViewedTaskDefinition = null;
    }

    partial void OnTaskDetailTabChanged(int value)
    {
        if (IsTaskDetailOpen)
        {
            RecordNavigation();
        }
    }

    [RelayCommand]
    private async Task OpenTaskSourceAsync(TaskDetailSourceItem source)
    {
        var registration = SelectedProject?.Registration;
        var id = source.Source.Definition?.IssueId ?? ManagedIssues.FirstOrDefault(item =>
            item.Source.Issue.Id == source.Source.Source.IssueId)?.Id;
        if (id is { } issueId && await NavigateToManagedIssueAsync(issueId).ConfigureAwait(true))
        {
            return;
        }

        if (registration is not null && SelectedProject is { } project && project.Registration == registration
            && project.Issues.Issues.Any(item => item.Issue.Id == source.Source.Source.IssueId))
        {
            SelectedProjectTab = 0;
            ShowIssueDetail(source.Source.Source.IssueId);
        }
    }

    [RelayCommand]
    private void OpenTaskPrerequisite(TaskPrerequisite prerequisite)
    {
        if (ProjectTasks.FirstOrDefault(item => item.Task.Id == prerequisite.TaskId) is not { } task)
        {
            return;
        }

        OpenTaskDetail(task);
    }
}