// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowStateStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Agents.Planning;
using DevAgents.Application.Agents;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

internal sealed class TaskWorkflowStateStore(
    ITaskRepository store,
    TimeProvider time,
    IAgentExecutionGateway agents,
    Action<Guid, RepositoryIdentity, int, string?, string?> raiseStateChanged)
{
    public async Task<PreparedTask?> LoadForDispatchAsync(
        Guid projectStateId, RepositoryIdentity project, string checkout, int taskId, CancellationToken cancellationToken)
    {
        var task = await store.FindTaskAsync(projectStateId, project, checkout, taskId, cancellationToken).ConfigureAwait(false);
        if (task is null || !NeedsPauseRecovery(task))
        {
            return task;
        }

        // The pause request is durable even if saving the interrupted attempt failed. Recheck under the task store lock.
        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        task = claim.Data.Tasks.SingleOrDefault(item => item.Id == taskId);
        if (task is null || !NeedsPauseRecovery(task))
        {
            return task;
        }

        const string summary = "Recovered an unfinished pause. Inspect the original worktree and index before editing.";
        var recovered = SettleOrphanedTask(task, time.GetUtcNow(), summary);
        await CommitTaskAsync(claim, recovered, cancellationToken).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, taskId, null, summary);
        return recovered;

        static bool NeedsPauseRecovery(PreparedTask current)
        {
            return !current.IsArchived && current.LastControlAction == TaskControlAction.Start
                && current.ControlHistory?.Any(item => item.Action == TaskControlAction.Pause) == true
                && HasRunningAttempt(current);
        }
    }

    public async Task<TaskWorkflowRevision> EnsureActiveWorkflowRevisionAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        PreparedTask task,
        TaskWorkflowProfile defaultProfile,
        CancellationToken cancellationToken)
    {
        var existing = task.WorkflowRevisions?.LastOrDefault(rev => rev.DefinitionRevision == task.Current.Revision);
        if (existing?.Stages.Any(stage => stage.Kind == TaskWorkflowStageKind.Planning) == true)
        {
            return existing;
        }

        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var current = claim.Data.Tasks.Single(item => item.Id == task.Id);
        var latest = current.WorkflowRevisions?.LastOrDefault(rev => rev.DefinitionRevision == current.Current.Revision);
        if (latest is not null)
        {
            if (latest.Stages.Any(stage => stage.Kind == TaskWorkflowStageKind.Planning))
            {
                return latest;
            }

            var nextStageId = latest.Stages.Concat(latest.Slices.SelectMany(slice => slice.Stages))
                .Select(stage => stage.Id)
                .DefaultIfEmpty(0)
                .Max() + 1;
            var appendedPlanning = new TaskWorkflowStage(nextStageId, "Planning", TaskWorkflowStageKind.Planning, []);
            var updatedLatest = latest with
            {
                Profile = latest.Profile ?? defaultProfile,
                Stages = [.. latest.Stages, appendedPlanning,],
            };
            await CommitTaskAsync(claim, ReplaceWorkflowRevision(current, updatedLatest), cancellationToken)
                .ConfigureAwait(false);
            raiseStateChanged(projectStateId, project, task.Id, appendedPlanning.Title, null);
            return updatedLatest;
        }

        var nextRevisionNumber = (current.WorkflowRevisions?.Count ?? 0) + 1;
        var planningStage = new TaskWorkflowStage(1, "Planning", TaskWorkflowStageKind.Planning, []);
        var created = new TaskWorkflowRevision(nextRevisionNumber, current.Current.Revision, [planningStage,], [], defaultProfile);
        var updatedTask = current with { WorkflowRevisions = [.. current.WorkflowRevisions ?? [], created,], };
        await CommitTaskAsync(claim, updatedTask, cancellationToken).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, task.Id, planningStage.Title, null);
        return created;
    }

    public async Task<TaskWorkflowRevision> OpenNextWorkflowRevisionAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        int definitionRevision,
        TaskWorkflowProfile profile,
        CancellationToken cancellationToken)
    {
        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var current = claim.Data.Tasks.Single(item => item.Id == taskId);
        var nextRevisionNumber = (current.WorkflowRevisions?.Count ?? 0) + 1;
        var planningStage = new TaskWorkflowStage(1, "Planning", TaskWorkflowStageKind.Planning, []);
        var created = new TaskWorkflowRevision(nextRevisionNumber, definitionRevision, [planningStage,], [], profile);
        var updatedTask = current with { WorkflowRevisions = [.. current.WorkflowRevisions ?? [], created,], };
        await CommitTaskAsync(claim, updatedTask, cancellationToken).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, taskId, planningStage.Title, $"Opened workflow r{nextRevisionNumber}");
        return created;
    }

    public async Task<TaskWorkflowRevision> AppendAttemptAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        int workflowRevision,
        int stageId,
        TaskWorkflowAttempt attempt,
        CancellationToken cancellationToken)
    {
        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var currentTask = claim.Data.Tasks.Single(item => item.Id == taskId);
        var rev = currentTask.WorkflowRevisions!.Single(item => item.Revision == workflowRevision);
        var updated = UpdateStageInRevision(
            rev,
            stageId,
            stage => stage with
            {
                Attempts = [.. stage.Attempts, attempt with { Number = stage.Attempts.Count + 1, },],
            });
        await CommitTaskAsync(claim, ReplaceWorkflowRevision(currentTask, updated), cancellationToken).ConfigureAwait(false);
        return updated;
    }

#pragma warning disable RCS1231
    public Task<TaskWorkflowRevision> BeginAgentAttemptAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        int workflowRevision,
        TaskWorkflowStage stage,
        string? candidateRevision,
        string summary,
        AgentRoleAssignment? roleAssignment,
        CancellationToken cancellationToken)
    {
        var (runtime, modelId, effort) = agents.PreviewExecutor(roleAssignment);
        return AppendAttemptAsync(
            projectStateId, project, checkout, taskId, workflowRevision, stage.Id,
            new TaskWorkflowAttempt(
                stage.Attempts.Count + 1,
                TaskWorkflowAttemptState.Running,
                TaskWorkflowActor.Agent,
                time.GetUtcNow(),
                null,
                candidateRevision,
                summary,
                [],
                runtime,
                modelId,
                null,
                null,
                effort),
            cancellationToken);
    }

    public Task<TaskWorkflowRevision> BeginHarnessAttemptAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        int workflowRevision,
        TaskWorkflowStage stage,
        string? candidateRevision,
        string summary,
        CancellationToken cancellationToken)
    {
        return AppendAttemptAsync(
            projectStateId, project, checkout, taskId, workflowRevision, stage.Id,
            new TaskWorkflowAttempt(
                stage.Attempts.Count + 1,
                TaskWorkflowAttemptState.Running,
                TaskWorkflowActor.Harness,
                time.GetUtcNow(),
                null,
                candidateRevision,
                summary,
                []),
            cancellationToken);
    }
#pragma warning restore RCS1231

    public async Task<TaskWorkflowRevision> CompleteAttemptAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        int workflowRevision,
        int stageId,
        TaskWorkflowAttemptState state,
        string summary,
        IReadOnlyList<TaskWorkflowEvidence> evidence,
        AgentRunResult? runResult,
        string? candidateRevision,
        CancellationToken cancellationToken)
    {
        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var currentTask = claim.Data.Tasks.Single(item => item.Id == taskId);
        var rev = currentTask.WorkflowRevisions!.Single(item => item.Revision == workflowRevision);
        var now = time.GetUtcNow();
        var updated = UpdateStageInRevision(
            rev,
            stageId,
            stage => FinishLastAttempt(stage, state, summary, evidence, runResult, candidateRevision, now));
        await CommitTaskAsync(claim, ReplaceWorkflowRevision(currentTask, updated), cancellationToken).ConfigureAwait(false);
        return updated;
    }

    public async Task<TaskWorkflowRevision> ReopenLastSliceForReworkAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        TaskWorkflowRevision workflow,
        string failureDigest,
        CancellationToken cancellationToken)
    {
        var targetSlice = workflow.Slices[^1];
        var targetStage = targetSlice.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Implementation)
            ?? targetSlice.Stages[^1];

        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var currentTask = claim.Data.Tasks.Single(item => item.Id == taskId);
        var rev = currentTask.WorkflowRevisions!.Single(item => item.Revision == workflow.Revision);
        var now = time.GetUtcNow();
        var reopenedAttempt = new TaskWorkflowAttempt(
            targetStage.Attempts.Count + 1,
            TaskWorkflowAttemptState.Failed,
            TaskWorkflowActor.Harness,
            now,
            now,
            null,
            failureDigest,
            []);
        var updatedStage = targetStage with { Attempts = [.. targetStage.Attempts, reopenedAttempt,], };
        var updatedSlice = targetSlice with
        {
            Stages = targetSlice.Stages.Select(s => s.Id == targetStage.Id ? updatedStage : s).ToArray(),
        };
        var updatedRev = rev with
        {
            Slices = rev.Slices.Select(s => s.Id == targetSlice.Id ? updatedSlice : s).ToArray(),
        };
        await CommitTaskAsync(claim, ReplaceWorkflowRevision(currentTask, updatedRev), cancellationToken).ConfigureAwait(false);
        return updatedRev;
    }

    public async Task<PreparedTask> SaveDeliveryRecordAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        TaskDeliveryRecord record,
        CancellationToken cancellationToken)
    {
        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var current = claim.Data.Tasks.Single(item => item.Id == taskId);
        var updated = current with { Delivery = record, WorktreeBranch = record.BranchName, };
        await CommitTaskAsync(claim, updated, cancellationToken).ConfigureAwait(false);
        return updated;
    }

    public async Task<PreparedTask> ReloadTaskAsync(
        Guid projectStateId, RepositoryIdentity project, string checkout, int taskId, CancellationToken cancellationToken)
    {
        var data = await store.ReadAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        return data.Tasks.Single(item => item.Id == taskId);
    }

    public async Task SettleRunningAttemptAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string resolvedCheckout,
        int taskId,
        TaskWorkflowAttemptState terminalState,
        string summary)
    {
        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, resolvedCheckout, CancellationToken.None)
            .ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var task = claim.Data.Tasks.SingleOrDefault(item => item.Id == taskId);
        if (task is null)
        {
            return;
        }

        var now = time.GetUtcNow();
        if (task.WorkflowRevisions is not { Count: > 0, })
        {
            if (terminalState != TaskWorkflowAttemptState.Failed)
            {
                return;
            }

            var failedAttempt = new TaskWorkflowAttempt(
                1,
                TaskWorkflowAttemptState.Failed,
                TaskWorkflowActor.Harness,
                now,
                now,
                task.Current.PlanningRevision,
                summary,
                []);
            var stage = new TaskWorkflowStage(1, "Planning", TaskWorkflowStageKind.Planning, [failedAttempt,]);
            var created = new TaskWorkflowRevision(
                1, task.Current.Revision, [stage,], [], TaskWorkflowProfileClassifier.InferDefault(task.Current));
            await CommitTaskAsync(
                claim, task with { WorkflowRevisions = [created,], }, CancellationToken.None).ConfigureAwait(false);
            raiseStateChanged(projectStateId, project, taskId, stage.Title, summary);
            return;
        }

        var latest = task.WorkflowRevisions[^1];
        var changed = false;

        TaskWorkflowStage SettleStage(TaskWorkflowStage stage)
        {
            if (stage.Attempts.Count == 0 || stage.Attempts[^1].State != TaskWorkflowAttemptState.Running)
            {
                return stage;
            }

            changed = true;
            return FinishLastAttempt(stage, terminalState, summary, [], null, stage.Attempts[^1].CandidateRevision, now);
        }

        var updatedRevision = latest with
        {
            Stages = latest.Stages.Select(SettleStage).ToArray(),
            Slices = latest.Slices.Select(slice => slice with { Stages = slice.Stages.Select(SettleStage).ToArray(), }).ToArray(),
        };
        if (!changed)
        {
            if (terminalState != TaskWorkflowAttemptState.Failed)
            {
                return;
            }

            var hasRecordedFailure = latest.Stages
                .Concat(latest.Slices.SelectMany(slice => slice.Stages))
                .Any(stage => stage.Attempts.Count > 0 && stage.Attempts[^1].State == TaskWorkflowAttemptState.Failed);
            if (hasRecordedFailure)
            {
                return;
            }

            var nextStageId = latest.Stages.Concat(latest.Slices.SelectMany(slice => slice.Stages))
                .Select(stage => stage.Id)
                .DefaultIfEmpty(0)
                .Max() + 1;
            var failedAttempt = new TaskWorkflowAttempt(
                1,
                TaskWorkflowAttemptState.Failed,
                TaskWorkflowActor.Harness,
                now,
                now,
                task.Current.PlanningRevision,
                summary,
                []);
            var errorStage = new TaskWorkflowStage(nextStageId, "Execution Error", TaskWorkflowStageKind.Planning, [failedAttempt,]);
            updatedRevision = latest with { Stages = [.. latest.Stages, errorStage,], };
        }

        await CommitTaskAsync(claim, ReplaceWorkflowRevision(task, updatedRevision), CancellationToken.None).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, taskId, null, summary);
    }

    public async Task ReconcileOrphanedProjectRunsAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        Func<int, bool> isTaskActive,
        CancellationToken cancellationToken)
    {
        var snapshot = await store.ReadAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        var hasOrphan = snapshot.Tasks.Any(task =>
            !task.IsArchived
            && !isTaskActive(task.Id)
            && HasRunningAttempt(task));
        if (!hasOrphan)
        {
            return;
        }

        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var now = time.GetUtcNow();
        var reconciledTaskIds = new List<int>();
        var updatedTasks = claim.Data.Tasks.Select(task =>
        {
            if (task.IsArchived || isTaskActive(task.Id) || !HasRunningAttempt(task))
            {
                return task;
            }

            var settled = SettleOrphanedTask(task, now,
                "Previous execution was interrupted when DevAgents stopped. Click Start to resume.");
            reconciledTaskIds.Add(task.Id);
            return settled;
        }).ToArray();

        if (reconciledTaskIds.Count == 0)
        {
            return;
        }

        await claim.CommitAsync(claim.Data with { Tasks = updatedTasks, }, cancellationToken).ConfigureAwait(false);
        foreach (var taskId in reconciledTaskIds)
        {
            raiseStateChanged(projectStateId, project, taskId, null, "Recovered interrupted workflow run.");
        }
    }

    public static TaskWorkflowStage FinishLastAttempt(
        TaskWorkflowStage stage,
        TaskWorkflowAttemptState state,
        string summary,
        IReadOnlyList<TaskWorkflowEvidence> evidence,
        AgentRunResult? runResult,
        string? candidateRevision,
        in DateTimeOffset finishedAt)
    {
        if (stage.Attempts.Count == 0)
        {
            return stage;
        }

        var last = stage.Attempts[^1];
        var settled = last with
        {
            State = state,
            FinishedAt = finishedAt < last.StartedAt ? last.StartedAt : finishedAt,
            CandidateRevision = candidateRevision ?? last.CandidateRevision,
            Summary = summary,
            Evidence = evidence.Count > 0 ? evidence : last.Evidence,
            Runtime = runResult?.Runtime ?? last.Runtime,
            ModelId = runResult?.ModelId ?? last.ModelId,
            SessionId = runResult?.SessionId ?? last.SessionId,
            RunId = runResult?.RunId ?? last.RunId,
            ReasoningEffort = runResult?.ReasoningEffort ?? last.ReasoningEffort,
            TokenUsage = runResult?.TokenUsage ?? last.TokenUsage,
        };
        return stage with { Attempts = [.. stage.Attempts.Take(stage.Attempts.Count - 1), settled,], };
    }

    public static TaskWorkflowRevision UpdateStageInRevision(
        TaskWorkflowRevision revision, int stageId, Func<TaskWorkflowStage, TaskWorkflowStage> update)
    {
        return revision with
        {
            Stages = revision.Stages.Select(stage => stage.Id == stageId ? update(stage) : stage).ToArray(),
            Slices = revision.Slices.Select(slice => slice with
            {
                Stages = slice.Stages.Select(stage => stage.Id == stageId ? update(stage) : stage).ToArray(),
            }).ToArray(),
        };
    }

    public static PreparedTask ReplaceWorkflowRevision(PreparedTask task, TaskWorkflowRevision updated)
    {
        var list = (task.WorkflowRevisions ?? []).Select(item => item.Revision == updated.Revision ? updated : item).ToArray();
        return task with { WorkflowRevisions = list, };
    }

    public static async Task CommitTaskAsync(
        ITaskUnitOfWork claim, PreparedTask updatedTask, CancellationToken cancellationToken)
    {
        var updatedData = claim.Data with
        {
            Tasks = claim.Data.Tasks.Select(item => item.Id == updatedTask.Id ? updatedTask : item).ToArray(),
        };
        await claim.CommitAsync(updatedData, cancellationToken).ConfigureAwait(false);
    }

    public static bool HasPassedValidationForCurrentDefinition(PreparedTask task)
    {
        return task.WorkflowRevisions?.Any(rev =>
            rev.DefinitionRevision == task.Current.Revision
            && rev.Stages.Any(stage =>
                stage.Kind == TaskWorkflowStageKind.Validation
                && stage.Attempts.Any(attempt => attempt.State == TaskWorkflowAttemptState.Passed))) == true;
    }

    public static bool IsStagePassed(TaskWorkflowStage stage)
    {
        return stage.Attempts.Count > 0 && stage.Attempts[^1].State == TaskWorkflowAttemptState.Passed;
    }

    private static bool HasRunningAttempt(PreparedTask task)
    {
        return task.WorkflowRevisions?.Any(rev =>
            rev.Stages.Concat(rev.Slices.SelectMany(slice => slice.Stages))
                .Any(stage => stage.Attempts.Count > 0 && stage.Attempts[^1].State == TaskWorkflowAttemptState.Running)) == true;
    }

    private static PreparedTask SettleOrphanedTask(PreparedTask task, DateTimeOffset now, string summary)
    {
        var updatedRevisions = task.WorkflowRevisions!
            .Select(rev => rev with
            {
                Stages = rev.Stages.Select(SettleStage).ToArray(),
                Slices = rev.Slices.Select(slice => slice with { Stages = slice.Stages.Select(SettleStage).ToArray(), }).ToArray(),
            })
            .ToArray();
        return task with { WorkflowRevisions = updatedRevisions, };

        TaskWorkflowStage SettleStage(TaskWorkflowStage stage)
        {
            return stage.Attempts.Count > 0 && stage.Attempts[^1].State == TaskWorkflowAttemptState.Running
                ? FinishLastAttempt(
                    stage,
                    TaskWorkflowAttemptState.Interrupted,
                    summary,
                    [],
                    null,
                    stage.Attempts[^1].CandidateRevision,
                    now)
                : stage;
        }
    }
}