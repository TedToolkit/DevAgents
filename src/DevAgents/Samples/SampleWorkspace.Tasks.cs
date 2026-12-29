// -----------------------------------------------------------------------
// <copyright file="SampleWorkspace.Tasks.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;

namespace DevAgents.Samples;

internal sealed partial class SampleWorkspace : ITaskRepository, ITaskWorkflowExecutor
{
    public event EventHandler<TaskWorkflowChangedEventArgs>? WorkflowChanged
    {
        add
        {
        }

        remove
        {
        }
    }

    public bool IsRunning(in Guid projectStateId, int taskId)
    {
        foreach (var project in _projects)
        {
            if (project.Preview.Project.Registration.ProjectStateId == projectStateId)
            {
                return project.Tasks.Tasks.Any(item => item.Task.Id == taskId && item.IsRunning);
            }
        }

        return false;
    }

    public Task<TaskProjectData> ReadAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken)
    {
        var sample = Project(project.RepositoryId);
        if (sample.Preview.Project.Registration.ProjectStateId != projectStateId || sample.Preview.Project.Registration.Identity != project)
        {
            throw ReadOnly();
        }

        var tasks = sample.Preview.Tasks;
        return Task.FromResult(TaskProjectData.Empty(projectStateId, project) with
        {
            Tasks = tasks,
            TaskHighWater = tasks.Count,
            IssueSnapshots = sample.Tasks.IssueSnapshots,
        });
    }

    public async Task<PreparedTask?> FindTaskAsync(Guid projectStateId, RepositoryIdentity project, string checkout, int taskId,
        CancellationToken cancellationToken)
    {
        var data = await ReadAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        return data.Tasks.FirstOrDefault(item => item.Id == taskId);
    }

    public Task<TaskPreparation?> FindPreparationAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        Guid preparationId, CancellationToken cancellationToken)
    {
        return Task.FromResult<TaskPreparation?>(null);
    }

    public Task<TaskProjectView> ReadPreviewAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(new TaskProjectView([], [], [], []));
    }

    public Task<TResult> UpdatePreviewAsync<TResult>(Guid projectStateId, RepositoryIdentity project, string checkout,
        Func<TaskProjectView, (TaskProjectView View, TResult Result)> update, CancellationToken cancellationToken)
    {
        throw ReadOnly();
    }

    public Task<ITaskUnitOfWork> BeginUnitOfWorkAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken)
    {
        throw ReadOnly();
    }

    public void NotifyWorkflowChanged(in Guid projectStateId, RepositoryIdentity project, int taskId, string? stageTitle = null,
        string? message = null, TaskWorkflowChangeKind kind = TaskWorkflowChangeKind.StateChanged)
    {
    }

    public Task StartOrResumeAsync(string root, Guid projectStateId, RepositoryIdentity project, int taskId,
        TaskValidationHandler validateTask, CancellationToken cancellationToken)
    {
        throw ReadOnly();
    }

    public Task ReconcileOrphanedRunsAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task PauseAsync(Guid projectStateId, int taskId, CancellationToken cancellationToken)
    {
        throw ReadOnly();
    }

    public Task CancelAsync(Guid projectStateId, RepositoryIdentity project, string checkout, int taskId, string? branchName,
        CancellationToken cancellationToken)
    {
        throw ReadOnly();
    }

    public Task ReconcileOpenPullRequestsAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task WaitForIdleAsync(Guid projectStateId, int taskId, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}