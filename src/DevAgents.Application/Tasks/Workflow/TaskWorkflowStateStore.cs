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
    Action<Guid, RepositoryIdentity, int, string?, string?> raiseStateChanged,
    Action<WorkflowAttemptHandle, bool>? trackAttempt = null)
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

    public async Task<WorkflowAttemptHandle> BeginAttemptAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        TaskWorkflowRevision workflow,
        TaskWorkflowStage stage,
        TaskWorkflowActor actor,
        string? candidateRevision,
        string summary,
        AgentRoleAssignment? roleAssignment,
        CancellationToken cancellationToken)
    {
        var (_, started) = await AppendAttemptAsync(
            projectStateId, project, checkout, taskId, workflow, stage, actor, TaskWorkflowAttemptState.Running,
            summary, candidateRevision, roleAssignment, cancellationToken).ConfigureAwait(false);
        var handle = new WorkflowAttemptHandle(projectStateId, project, taskId, workflow.DefinitionRevision, workflow.Revision,
            stage.Id, started);
        trackAttempt?.Invoke(handle, true);
        return handle;
    }

    public async Task SettleNeedsInputAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        TaskWorkflowRevision workflow,
        TaskWorkflowStage stage,
        string reason,
        CancellationToken cancellationToken)
    {
        _ = await AppendAttemptAsync(
            projectStateId, project, checkout, taskId, workflow, stage, TaskWorkflowActor.Harness,
            TaskWorkflowAttemptState.NeedsInput, reason, null, null, cancellationToken).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, taskId, stage.Title, reason);
    }

    public async Task RequireRunningAsync(WorkflowAttemptHandle handle, string checkout, CancellationToken cancellationToken)
    {
        var data = await store.ReadAsync(handle.ProjectStateId, handle.Project, checkout, cancellationToken).ConfigureAwait(false);
        var (task, _, stage) = handle.Resolve(data);
        if (!task.IsArchived && stage.Attempts[^1].State == TaskWorkflowAttemptState.Running)
        {
            return;
        }

        throw handle.Rejected("Attempt is no longer active");
    }

    public async Task<TaskWorkflowRevision> CompleteAndAdvanceAsync(
        WorkflowAttemptHandle handle,
        string checkout,
        TaskWorkflowAttemptState state,
        string summary,
        IReadOnlyList<TaskWorkflowEvidence> evidence,
        AgentRunResult? runResult,
        string? candidateRevision,
        CancellationToken cancellationToken)
    {
        var accepted = await CompleteAttemptAsync(
            handle, checkout, state, summary, evidence, runResult, candidateRevision, cancellationToken).ConfigureAwait(false);
        return accepted?.WorkflowRevisions![^1] ?? throw handle.Rejected("Duplicate completion already processed");
    }

    public async Task<PreparedTask?> CompleteAttemptAsync(
        WorkflowAttemptHandle handle,
        string checkout,
        TaskWorkflowAttemptState state,
        string summary,
        IReadOnlyList<TaskWorkflowEvidence> evidence,
        AgentRunResult? runResult,
        string? candidateRevision,
        CancellationToken cancellationToken,
        Func<TaskWorkflowRevision, TaskWorkflowRevision>? applyPlan = null,
        string? branch = null)
    {
        if (state == TaskWorkflowAttemptState.Running)
        {
            throw handle.Rejected("A completion requires a terminal result");
        }

        var claim = await store.BeginUnitOfWorkAsync(handle.ProjectStateId, handle.Project, checkout, cancellationToken)
            .ConfigureAwait(false);
        PreparedTask updatedTask;
        string title;
        await using (claim.ConfigureAwait(false))
        {
            var (task, workflow, stage) = handle.Resolve(claim.Data, state);
            var current = stage.Attempts[^1];
            var settled = FinishAttempt(handle.Started, state, summary, evidence, runResult, candidateRevision,
                current.FinishedAt ?? time.GetUtcNow());
            if (current.State != TaskWorkflowAttemptState.Running)
            {
                if (current == settled with { Evidence = current.Evidence, }
                    && current.Evidence.SequenceEqual(settled.Evidence))
                {
                    return null;
                }

                throw handle.Rejected($"Conflicting completion (already {current.State})");
            }

            if (task.IsDone)
            {
                throw handle.Rejected("Task is archived");
            }

            title = stage.Title;
            var updated = UpdateStageInRevision(workflow, stage.Id, s => ReplaceLastAttempt(s, settled));
            updatedTask = ReplaceWorkflowRevision(task, applyPlan?.Invoke(updated) ?? updated) with
            {
                WorktreeBranch = branch ?? task.WorktreeBranch,
            };
            await CommitTaskAsync(claim, updatedTask, cancellationToken).ConfigureAwait(false);
        }

        trackAttempt?.Invoke(handle, false);
        raiseStateChanged(handle.ProjectStateId, handle.Project, handle.TaskId, title, summary);
        return updatedTask;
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

        var (updated, _) = await AppendAttemptAsync(
            projectStateId, project, checkout, taskId, workflow, targetStage, TaskWorkflowActor.Harness,
            TaskWorkflowAttemptState.Failed, failureDigest, null, null, cancellationToken).ConfigureAwait(false);
        return updated;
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
        DeliveryLifecycle.Check(current.Delivery?.DeliveryPhase, record.DeliveryPhase);
        var updated = current with { Delivery = record, WorktreeBranch = record.BranchName, };
        await CommitTaskAsync(claim, updated, cancellationToken).ConfigureAwait(false);
        return updated;
    }

    public async Task<(Dictionary<long, int> Numbers, HashSet<long> Closing)> DeliverySourcesAsync(
        Guid projectStateId, RepositoryIdentity project, string checkout, PreparedTask task, CancellationToken cancellationToken)
    {
        if (task.Current.Sources.Count == 0)
        {
            return ([], []);
        }

        var data = await store.ReadAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        var closing = new HashSet<long>();
        foreach (var source in task.Current.Sources)
        {
            var id = source.Source.IssueId;
            var inventory = data.Inventories.FirstOrDefault(item => item.Source == source.Source);
            if (inventory is { Requirements.Count: > 0, }
                && source.Coverage.Select(item => item.RequirementId).ToHashSet(StringComparer.Ordinal)
                    .SetEquals(inventory.Requirements.Select(item => item.Id))
                && !data.Tasks.Any(other => other.Id != task.Id && !other.IsArchived
                    && other.Current.Sources.Any(item => item.Source.IssueId == id)))
            {
                closing.Add(id);
            }
        }

        return (data.SourceNumbers(task), closing);
    }

    public async Task<PreparedTask> ReloadTaskAsync(
        Guid projectStateId, RepositoryIdentity project, string checkout, int taskId, CancellationToken cancellationToken)
    {
        var data = await store.ReadAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        return data.Tasks.Single(item => item.Id == taskId);
    }

    internal static async Task RecordStartupStopAsync(ITaskUnitOfWork claim, PreparedTask snapshot,
        DateTimeOffset now, Exception exception)
    {
        var current = claim.Data.Tasks.SingleOrDefault(item => item.Id == snapshot.Id);

        // Validation can already have saved its own failed attempt, or the owner may have stopped this start.
        if (current?.IsArchived != false || current.LastControlAction != TaskControlAction.Start
            || current.ControlHistory![^1] != snapshot.ControlHistory?[^1]
            || current.Current.Revision != snapshot.Current.Revision
            || current.WorkflowRevisions?.Count != snapshot.WorkflowRevisions?.Count || HasRunningAttempt(current))
        {
            return;
        }

        var machine = new TaskMachine(TaskDisplayStatus.Queued);
        if (exception is TaskSourceChangedException)
        {
            await machine.RequestInputAsync().ConfigureAwait(false);
        }
        else
        {
            await machine.FailAsync().ConfigureAwait(false);
        }

        var state = machine.State == TaskDisplayStatus.NeedsInput ? TaskWorkflowAttemptState.NeedsInput : TaskWorkflowAttemptState.Failed;
        var failure = new TaskWorkflowAttempt(1, state, TaskWorkflowActor.Harness,
            now, now, current.Current.PlanningRevision, exception.Message, [], AttemptId: Guid.NewGuid());
        var stage = new TaskWorkflowStage(1, "Task Completeness Validation", TaskWorkflowStageKind.Validation, [failure,]);
        var revisions = current.WorkflowRevisions ?? [];
        var workflow = new TaskWorkflowRevision(revisions.Count + 1, current.Current.Revision, [stage,], []);
        await CommitTaskAsync(claim, current with { WorkflowRevisions = [.. revisions, workflow,], }, CancellationToken.None)
            .ConfigureAwait(false);
    }

    public async Task RecordExecutionFailureAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        int definitionRevision,
        string summary)
    {
        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, CancellationToken.None).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var task = claim.Data.Tasks.SingleOrDefault(item => item.Id == taskId);
        if (task?.IsArchived != false || task.Current.Revision != definitionRevision || HasRunningAttempt(task))
        {
            return;
        }

        var latest = task.WorkflowRevisions is { Count: > 0, } revisions ? revisions[^1] : null;
        var stages = latest?.Stages.Concat(latest.Slices.SelectMany(slice => slice.Stages)).ToArray()
            ?? Array.Empty<TaskWorkflowStage>();
        if ((latest is not null && latest.DefinitionRevision != definitionRevision)
            || stages.Any(stage => stage.Attempts.Count > 0 && stage.Attempts[^1].State == TaskWorkflowAttemptState.Failed))
        {
            return;
        }

        var now = time.GetUtcNow();
        var failure = new TaskWorkflowAttempt(1, TaskWorkflowAttemptState.Failed, TaskWorkflowActor.Harness,
            now, now, task.Current.PlanningRevision, summary, [], AttemptId: Guid.NewGuid());
        var nextStageId = stages.Select(stage => stage.Id).DefaultIfEmpty(0).Max() + 1;
        var stage = new TaskWorkflowStage(nextStageId, latest is null ? "Planning" : "Execution Error",
            TaskWorkflowStageKind.Planning, [failure,]);
        var updated = latest is null
            ? task with
            {
                WorkflowRevisions = [new(1, definitionRevision, [stage,], [], TaskWorkflowProfileClassifier.InferDefault(task.Current)),],
            }
            : ReplaceWorkflowRevision(task, latest with { Stages = [.. latest.Stages, stage,], });
        await CommitTaskAsync(claim, updated, CancellationToken.None).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, taskId, stage.Title, summary);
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

            var settled = InterruptOnRestart(task, now,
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

    internal static TaskWorkflowAttempt FinishAttempt(
        TaskWorkflowAttempt last,
        TaskWorkflowAttemptState state,
        string summary,
        IReadOnlyList<TaskWorkflowEvidence> evidence,
        AgentRunResult? runResult,
        string? candidateRevision,
        in DateTimeOffset finishedAt)
    {
        return last with
        {
            State = Lifecycle.Finish(last.State, state),
            FinishedAt = finishedAt < last.StartedAt ? last.StartedAt : finishedAt,
            CandidateRevision = candidateRevision ?? last.CandidateRevision,
            Summary = summary,
            Evidence = evidence.Count > 0 ? evidence : last.Evidence,
            Runtime = runResult?.Runtime ?? last.Runtime,
            ModelId = runResult?.ModelId ?? last.ModelId,
            SessionId = runResult?.SessionId ?? last.SessionId,
            SessionProfileDirectory = runResult?.ProfileDirectory ?? last.SessionProfileDirectory,
            RunId = runResult?.RunId ?? last.RunId,
            ReasoningEffort = runResult?.ReasoningEffort ?? last.ReasoningEffort,
            TokenUsage = runResult?.TokenUsage ?? last.TokenUsage,
        };
    }

    internal static TaskWorkflowStage ReplaceLastAttempt(TaskWorkflowStage stage, TaskWorkflowAttempt settled)
    {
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
        return LatestValidation(task)?.State == TaskWorkflowAttemptState.Passed;
    }

    internal static TaskWorkflowAttempt? LatestValidation(PreparedTask task)
    {
        return task.WorkflowRevisions?.Where(revision => revision.DefinitionRevision == task.Current.Revision)
            .SelectMany(revision => revision.Stages).Where(stage => stage.Kind == TaskWorkflowStageKind.Validation)
            .SelectMany(stage => stage.Attempts).LastOrDefault();
    }

    public static bool IsStagePassed(TaskWorkflowStage stage)
    {
        return stage.Attempts.Count > 0 && stage.Attempts[^1].State == TaskWorkflowAttemptState.Passed;
    }

    private async Task<(TaskWorkflowRevision Workflow, TaskWorkflowAttempt Attempt)> AppendAttemptAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        TaskWorkflowRevision workflow,
        TaskWorkflowStage expectedStage,
        TaskWorkflowActor actor,
        TaskWorkflowAttemptState state,
        string summary,
        string? candidateRevision,
        AgentRoleAssignment? roleAssignment,
        CancellationToken cancellationToken)
    {
        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var task = claim.Data.Tasks.SingleOrDefault(item => item.Id == taskId);
        var latest = task?.WorkflowRevisions is { Count: > 0, } revisions ? revisions[^1] : null;
        if (claim.Data.WorkspaceId != projectStateId || claim.Data.Project != project || task?.IsArchived != false
            || task.Current.Revision != workflow.DefinitionRevision || latest?.Revision != workflow.Revision
            || latest.DefinitionRevision != workflow.DefinitionRevision)
        {
            throw new WorkflowAttemptException($"Cannot start an attempt for superseded Task {taskId}, workflow {workflow.Revision}.");
        }

        var stage = latest.Stages.Concat(latest.Slices.SelectMany(slice => slice.Stages))
            .SingleOrDefault(s => s.Id == expectedStage.Id);
        if (stage is null || (stage.Attempts.Count > 0 && stage.Attempts[^1].State == TaskWorkflowAttemptState.Running))
        {
            throw new WorkflowAttemptException($"Task {taskId} stage {expectedStage.Id} is missing or already running.");
        }

        if (state == TaskWorkflowAttemptState.Failed && stage.Attempts.Count != expectedStage.Attempts.Count)
        {
            throw new WorkflowAttemptException($"Task {taskId} stage {stage.Id} changed before rework.");
        }

        var (runtime, modelId, effort) = actor == TaskWorkflowActor.Agent ? agents.PreviewExecutor(roleAssignment) : default;
        var now = time.GetUtcNow();
        var attempt = new TaskWorkflowAttempt(stage.Attempts.Count + 1, state, actor, now,
            state == TaskWorkflowAttemptState.Running ? null : now, candidateRevision, summary, [],
            runtime, modelId, ReasoningEffort: effort, AttemptId: Guid.NewGuid());
        var updated = UpdateStageInRevision(latest, stage.Id, s => s with { Attempts = [.. s.Attempts, attempt,], });
        await CommitTaskAsync(claim, ReplaceWorkflowRevision(task, updated), cancellationToken).ConfigureAwait(false);
        return (updated, attempt);
    }

    private static bool HasRunningAttempt(PreparedTask task)
    {
        return task.WorkflowRevisions is { Count: > 0, } revisions
            && revisions[^1].Stages.Concat(revisions[^1].Slices.SelectMany(slice => slice.Stages))
                .Any(stage => stage.Attempts.Count > 0 && stage.Attempts[^1].State == TaskWorkflowAttemptState.Running);
    }

    internal static PreparedTask InterruptOnRestart(PreparedTask task, in DateTimeOffset now, string summary)
    {
        var settled = SettleOrphanedTask(task, now, summary);
        return task.LastControlAction == TaskControlAction.Start
            ? settled with { ControlHistory = [.. task.ControlHistory!, new(TaskControlAction.Pause, now, task.Current.Revision),], }
            : settled;
    }

    private static PreparedTask SettleOrphanedTask(PreparedTask task, DateTimeOffset now, string summary)
    {
        // Earlier workflow revisions are immutable, including any interrupted by a definition change.
        var latest = task.WorkflowRevisions![^1];
        return ReplaceWorkflowRevision(task, latest with
        {
            Stages = latest.Stages.Select(SettleStage).ToArray(),
            Slices = latest.Slices.Select(slice => slice with { Stages = slice.Stages.Select(SettleStage).ToArray(), }).ToArray(),
        });

        TaskWorkflowStage SettleStage(TaskWorkflowStage stage)
        {
            return stage.Attempts.Count > 0 && stage.Attempts[^1].State == TaskWorkflowAttemptState.Running
                ? ReplaceLastAttempt(stage, FinishAttempt(
                    stage.Attempts[^1],
                    TaskWorkflowAttemptState.Interrupted,
                    summary,
                    [],
                    null,
                    stage.Attempts[^1].CandidateRevision,
                    now))
                : stage;
        }
    }
}