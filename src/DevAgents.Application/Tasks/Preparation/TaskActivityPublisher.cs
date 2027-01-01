// -----------------------------------------------------------------------
// <copyright file="TaskActivityPublisher.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Activity;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Workspaces;

namespace DevAgents.Application.Tasks;

internal sealed class TaskActivityPublisher(WorkspaceService workspace, IAgentActivityService? activity, TimeProvider time)
{
    internal async Task PublishPreparationActivityAsync(Guid projectStateId, RepositoryIdentity project, TaskPreparation preparation,
        IReadOnlyList<PreparedTask> tasks, CancellationToken cancellationToken)
    {
        var key = $"prep-needs-input:{projectStateId}:{preparation.Id}";
        if (preparation.TaskIds.Count > 0)
        {
            var generated = tasks.Where(item => preparation.TaskIds.Contains(item.Id)).ToArray();
            var firstTitle = generated.FirstOrDefault()?.Current.Title;
            var anyNeedsConfirmation = generated.Any(item => item.Current.ConfirmationItems is { Count: > 0, });
            var target = AgentActivityPublisher.CreateTarget(
                workspace.State,
                project,
                projectStateId,
                ProjectObjectKind.Task,
                preparation.TaskIds[0],
                preparationId: preparation.Id,
                openChat: false);
            if (preparation.Status is PreparationStatus.NeedsInput or PreparationStatus.Failed || anyNeedsConfirmation)
            {
                await AgentActivityPublisher.TryPublishAsync(
                    activity,
                    AgentActivityRole.Planner,
                    AgentActivityEventKind.TaskPreparationNeedsConfirmation,
                    AgentActivityAttention.ActionRequired,
                    target,
                    time,
                    replacementKey: key,
                    subjectTitle: firstTitle,
                    count: preparation.TaskIds.Count,
                    detail: preparation.Diagnostic,
                    isSample: preparation.IsSample,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                return;
            }

            await AgentActivityPublisher.TryResolveAsync(activity, key, AgentActivityAttention.Resolved, cancellationToken)
                .ConfigureAwait(false);
            await AgentActivityPublisher.TryPublishAsync(
                activity,
                AgentActivityRole.Planner,
                AgentActivityEventKind.TasksPrepared,
                AgentActivityAttention.Informational,
                target,
                time,
                subjectTitle: firstTitle,
                count: preparation.TaskIds.Count,
                isSample: preparation.IsSample,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return;
        }

        if (preparation.Status is PreparationStatus.Prepared or PreparationStatus.NoAction)
        {
            await AgentActivityPublisher.TryResolveAsync(activity, key, AgentActivityAttention.Resolved, cancellationToken)
                .ConfigureAwait(false);
            await AgentActivityPublisher.TryPublishAsync(
                activity,
                AgentActivityRole.Planner,
                AgentActivityEventKind.TasksPrepared,
                AgentActivityAttention.Informational,
                AgentActivityPublisher.CreateTarget(workspace.State, project, projectStateId),
                time,
                count: 0,
                detail: preparation.Diagnostic,
                isSample: preparation.IsSample,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return;
        }

        if (preparation.Status is PreparationStatus.NeedsInput or PreparationStatus.Failed)
        {
            var eventKind = preparation.Status == PreparationStatus.NeedsInput
                ? AgentActivityEventKind.TaskPreparationNeedsInput
                : AgentActivityEventKind.TaskPreparationFailed;
            var target = AgentActivityPublisher.CreateTarget(
                workspace.State,
                project,
                projectStateId,
                preparationId: preparation.Id,
                openChat: true);
            await AgentActivityPublisher.TryPublishAsync(
                activity,
                AgentActivityRole.Planner,
                eventKind,
                AgentActivityAttention.ActionRequired,
                target,
                time,
                replacementKey: key,
                count: preparation.Questions.Count,
                detail: preparation.Diagnostic ?? (preparation.Questions is [var first, ..] ? first.Question : null),
                isSample: preparation.IsSample,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    internal async Task ResolveTaskPreparationAttentionAsync(Guid projectStateId, IReadOnlyList<TaskPreparation> preparations,
        int taskId, CancellationToken cancellationToken)
    {
        if (activity is null)
        {
            return;
        }

        await AgentActivityPublisher.TryResolveAsync(
            activity, $"task-validation:{projectStateId}:{taskId}", AgentActivityAttention.Resolved, cancellationToken)
            .ConfigureAwait(false);
        foreach (var preparation in preparations)
        {
            if (preparation.TaskIds.Contains(taskId))
            {
                await AgentActivityPublisher.TryResolveAsync(
                    activity, $"prep-needs-input:{projectStateId}:{preparation.Id}", AgentActivityAttention.Resolved, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    internal async Task PublishQueueExitAsync(string? root, Guid? projectStateId, RepositoryIdentity project,
        string projectName, int sourceCount, string? error)
    {
        if (activity is null)
        {
            return;
        }

        var current = workspace.State;
        var target = !string.IsNullOrWhiteSpace(root) && WorkspacePaths.SamePath(root, current.Root)
            ? AgentActivityPublisher.CreateTarget(current, project, projectStateId ?? Guid.Empty)
            : new AgentActivityTarget(root ?? "", projectStateId ?? Guid.Empty, project, projectName);
        await AgentActivityPublisher.TryPublishAsync(
            activity,
            AgentActivityRole.Planner,
            error is null ? AgentActivityEventKind.TaskPreparationCanceled : AgentActivityEventKind.TaskPreparationFailed,
            AgentActivityAttention.Informational,
            target,
            time,
            count: sourceCount,
            detail: error,
            cancellationToken: CancellationToken.None).ConfigureAwait(false);
    }

    internal async Task PublishTaskControlActivityAsync(Guid projectStateId, RepositoryIdentity project, PreparedTask task,
        TaskControlAction action, CancellationToken cancellationToken)
    {
        var (role, eventKind) = action switch
        {
            TaskControlAction.Start => (AgentActivityRole.Implementer, AgentActivityEventKind.TaskStarted),
            TaskControlAction.Pause => (AgentActivityRole.Coordinator, AgentActivityEventKind.TaskPaused),
            _ => (AgentActivityRole.Coordinator, AgentActivityEventKind.TaskCanceled),
        };
        var target = AgentActivityPublisher.CreateTarget(
            workspace.State,
            project,
            projectStateId,
            ProjectObjectKind.Task,
            task.Id);
        await AgentActivityPublisher.TryPublishAsync(
            activity,
            role,
            eventKind,
            AgentActivityAttention.Informational,
            target,
            time,
            subjectTitle: task.Current.Title,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    internal async Task PublishTaskValidationActivityAsync(Guid projectStateId, RepositoryIdentity project, PreparedTask task,
        TaskValidationResult validation, CancellationToken cancellationToken)
    {
        if (activity is null)
        {
            return;
        }

        var key = $"task-validation:{projectStateId}:{task.Id}";
        var target = AgentActivityPublisher.CreateTarget(
            workspace.State,
            project,
            projectStateId,
            ProjectObjectKind.Task,
            task.Id);
        if (validation.IsComplete)
        {
            await AgentActivityPublisher.TryPublishAsync(
                activity,
                AgentActivityRole.Planner,
                AgentActivityEventKind.TaskValidationPassed,
                AgentActivityAttention.Informational,
                target,
                time,
                subjectTitle: task.Current.Title,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return;
        }

        await AgentActivityPublisher.TryPublishAsync(
            activity,
            AgentActivityRole.Planner,
            AgentActivityEventKind.TaskValidationNeedsConfirmation,
            AgentActivityAttention.ActionRequired,
            target,
            time,
            replacementKey: key,
            subjectTitle: task.Current.Title,
            count: validation.Issues.Count,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}