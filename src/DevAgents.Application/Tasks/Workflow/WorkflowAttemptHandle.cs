// -----------------------------------------------------------------------
// <copyright file="WorkflowAttemptHandle.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

internal sealed record WorkflowAttemptHandle(
    Guid ProjectStateId,
    RepositoryIdentity Project,
    int TaskId,
    int DefinitionRevision,
    int WorkflowRevision,
    int StageId,
    TaskWorkflowAttempt Started)
{
    public (PreparedTask Task, TaskWorkflowRevision Workflow, TaskWorkflowStage Stage) Resolve(
        TaskProjectData data, TaskWorkflowAttemptState state = TaskWorkflowAttemptState.Running)
    {
        var task = data.Tasks.SingleOrDefault(item => item.Id == TaskId);
        if (data.WorkspaceId != ProjectStateId || data.Project != Project || task is null)
        {
            throw Rejected("Project or Task mismatch");
        }

        var workflow = task.WorkflowRevisions is { Count: > 0, } revisions ? revisions[^1] : null;
        if (task.Current.Revision != DefinitionRevision || workflow?.DefinitionRevision != DefinitionRevision
            || workflow.Revision != WorkflowRevision)
        {
            throw Rejected("Superseded definition or workflow revision");
        }

        var stage = workflow.Stages.Concat(workflow.Slices.SelectMany(slice => slice.Stages))
            .SingleOrDefault(item => item.Id == StageId);
        if (Started.AttemptId is not { } id || id == Guid.Empty
            || stage is not { Attempts.Count: > 0, } || stage.Attempts[^1].AttemptId != id)
        {
            throw Rejected("Missing or superseded stage attempt");
        }

        // Cancel is committed before the execution token is signalled. A result can arrive in that interval.
        if (task.LastControlAction == TaskControlAction.Cancel && state != TaskWorkflowAttemptState.Interrupted
            && stage.Attempts[^1].State == TaskWorkflowAttemptState.Running)
        {
            throw new WorkflowAttemptException($"Task {TaskId} was cancelled by the owner.") { OwnerCancelled = true, };
        }

        return (task, workflow, stage);
    }

    public WorkflowAttemptException Rejected(string reason)
    {
        return new($"{reason} for Task {TaskId}, definition {DefinitionRevision}, workflow {WorkflowRevision}, "
            + $"stage {StageId}, attempt {Started.AttemptId}.");
    }
}