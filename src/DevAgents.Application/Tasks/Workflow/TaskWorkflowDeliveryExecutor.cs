// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowDeliveryExecutor.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Agents;
using DevAgents.Agents.Planning;
using DevAgents.Application.Activity;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Workspaces;

using Microsoft.Extensions.Logging;

namespace DevAgents.Application.Tasks;

internal sealed partial class TaskWorkflowDeliveryExecutor(
    WorkspaceService workspace,
    ITaskWorktreeManager worktrees,
    ITaskDeliveryPublisher? deliveryPublisher,
    TaskWorkflowStateStore stateStore,
    TargetBranchDeliveryCoordinator gatekeeper,
    TimeProvider time,
    ILogger? logger,
    Action<Guid, RepositoryIdentity, int, string?, string?> raiseStateChanged,
    Func<Guid, RepositoryIdentity, PreparedTask, AgentActivityRole, AgentActivityEventKind,
        AgentActivityAttention, string?, CancellationToken, Task> publishActivity)
{
    public async Task<PreparedTask> EnsureInitialDraftPullRequestAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        PreparedTask task,
        string branchName,
        string worktreePath,
        string baseCommitSha,
        TaskWorkflowProfile profile,
        CancellationToken cancellationToken)
    {
        var effectiveMode = ResolveDeliveryMode(project, task);
        var totalSeconds = TaskWorkflowTimingSummary.CalculateTotalSeconds(task, task.Current.Revision);

        if (profile == TaskWorkflowProfile.Investigation || !IsPullRequestMode(effectiveMode)
            || deliveryPublisher is null)
        {
            var localRecord = task.Delivery ?? new(
                branchName,
                worktreePath,
                effectiveMode,
                IsDraft: true,
                State: "InProgress",
                LastCommitSha: baseCommitSha,
                TotalDurationSeconds: totalSeconds,
                UpdatedAt: time.GetUtcNow(),
                BaseCommitSha: baseCommitSha,
                DeliveryPhase: "InProgress");
            return await stateStore.SaveDeliveryRecordAsync(
                projectStateId, project, checkout, task.Id, localRecord, cancellationToken).ConfigureAwait(false);
        }

        if (task.Delivery?.PullRequestNumber is > 0)
        {
            return task;
        }

        var token = await workspace.TryReadProjectTokenAsync(project, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
        {
            var offlineRecord = new TaskDeliveryRecord(
                branchName,
                worktreePath,
                effectiveMode,
                IsDraft: true,
                State: "LocalBranch",
                LastCommitSha: baseCommitSha,
                TotalDurationSeconds: totalSeconds,
                UpdatedAt: time.GetUtcNow(),
                BaseCommitSha: baseCommitSha,
                DeliveryPhase: "LocalBranch");
            return await stateStore.SaveDeliveryRecordAsync(
                projectStateId, project, checkout, task.Id, offlineRecord, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            var assignedIssueIds = task.Delivery?.AssignedSourceIssueIds;
            var sourceIssueIds = task.Current.Sources
                .Select(source => source.Source.IssueId)
                .Where(id => id > 0)
                .Distinct()
                .ToArray();
            if (sourceIssueIds.Length > 0 && (assignedIssueIds is null || assignedIssueIds.Count == 0))
            {
                assignedIssueIds = await deliveryPublisher.AssignSourceIssuesToSelfAsync(
                    project, sourceIssueIds, token, cancellationToken).ConfigureAwait(false);
            }

            var draftCommitSha = await worktrees.CreateInitialCommitIfNeededAsync(
                worktreePath, baseCommitSha, $"chore(task-&{task.Id}): initialize workflow branch [skip ci]", cancellationToken)
                .ConfigureAwait(false);
            await worktrees.PushBranchAsync(worktreePath, branchName, token, project.Provider, cancellationToken)
                .ConfigureAwait(false);
            var workflow = task.WorkflowRevisions?.LastOrDefault(rev => rev.DefinitionRevision == task.Current.Revision);
            var body = workflow is not null
                ? TaskWorkflowTimingSummary.BuildDeliveryBody(task, workflow)
                : task.Current.Objective;
            var pr = await deliveryPublisher.EnsureDraftPullRequestAsync(
                new TaskDraftPullRequestRequest(
                    project,
                    branchName,
                    task.Current.TargetBranch,
                    task.Current.Title,
                    body,
                    task.Delivery?.PullRequestNumber,
                    AssignToSelf: true),
                token,
                cancellationToken).ConfigureAwait(false);

            var record = new TaskDeliveryRecord(
                branchName,
                worktreePath,
                effectiveMode,
                pr.Number,
                pr.Url,
                pr.IsDraft,
                pr.State,
                draftCommitSha,
                totalSeconds,
                body,
                time.GetUtcNow(),
                BaseCommitSha: baseCommitSha,
                DeliveryPhase: "DraftCreated",
                AssignedSourceIssueIds: assignedIssueIds);
            return await stateStore.SaveDeliveryRecordAsync(
                projectStateId, project, checkout, task.Id, record, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            if (logger is not null)
            {
                LogDraftPrSkipped(logger, ex, task.Id, ex.Message);
            }

            var fallbackRecord = new TaskDeliveryRecord(
                branchName,
                worktreePath,
                effectiveMode,
                IsDraft: true,
                State: "LocalBranch",
                LastCommitSha: baseCommitSha,
                TotalDurationSeconds: totalSeconds,
                UpdatedAt: time.GetUtcNow(),
                BaseCommitSha: baseCommitSha,
                DeliveryPhase: "LocalBranch",
                StatusMessage: $"Draft PR skipped (local branch fallback): {ex.Message}");
            return await stateStore.SaveDeliveryRecordAsync(
                projectStateId, project, checkout, task.Id, fallbackRecord, cancellationToken).ConfigureAwait(false);
        }
    }

#pragma warning disable RCS1231 // Async method cannot take an in parameter.
    public Task<TaskIntegrationOutcome> ExecuteDeliveryAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        TaskWorktreeHandle worktree,
        PreparedTask task,
        TaskWorkflowRevision workflow,
        string branchName,
        TaskWorkflowProfile profile,
        ProjectSetupObservation? setup,
        IReadOnlyList<string> scopePaths,
        CancellationToken cancellationToken)
#pragma warning restore RCS1231
    {
        return gatekeeper.IntegrateAsync(
            projectStateId, project, checkout, worktree, task, workflow,
            branchName, profile, setup, scopePaths, cancellationToken);
    }

    public async Task ReconcileOpenPullRequestsAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        ITaskRepository store,
        Func<int, bool>? isTaskActive,
        CancellationToken cancellationToken)
    {
        if (deliveryPublisher is null)
        {
            return;
        }

        var data = await store.ReadAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        var pending = data.Tasks
            .Where(t => !t.IsArchived
                && t.Delivery is { PullRequestNumber: > 0, }
                && (string.Equals(t.Delivery.DeliveryPhase, "ReadyForReview", StringComparison.Ordinal)
                    || (string.Equals(t.Delivery.DeliveryPhase, "WaitingForChecks", StringComparison.Ordinal)
                        && isTaskActive?.Invoke(t.Id) != true)))
            .ToArray();
        if (pending.Length == 0)
        {
            return;
        }

        var token = await workspace.TryReadProjectTokenAsync(project, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
        {
            return;
        }

        var deleteRemoteBranch = workspace.ResolveEffectiveDeleteRemoteBranchAfterMerge(project);
        foreach (var task in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var delivery = task.Delivery!;
            if (string.Equals(delivery.DeliveryPhase, "WaitingForChecks", StringComparison.Ordinal))
            {
                try
                {
                    await gatekeeper.TryReconcileWaitingPullRequestAsync(
                        projectStateId, project, checkout, task, token, deleteRemoteBranch, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
                {
                    if (logger is not null)
                    {
                        LogDraftPrSkipped(logger, ex, task.Id, ex.Message);
                    }
                }

                continue;
            }

            var prNumber = delivery.PullRequestNumber!.Value;
            TaskPullRequestStatusResult status;
            try
            {
                status = await deliveryPublisher.GetPullRequestStatusAsync(project, prNumber, token, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                if (logger is not null)
                {
                    LogDraftPrSkipped(logger, ex, task.Id, ex.Message);
                }

                continue;
            }

            if (status.IsMerged)
            {
                var remoteDeleted = false;
                if (deleteRemoteBranch)
                {
                    try
                    {
                        await deliveryPublisher.DeleteRemoteBranchAsync(project, delivery.BranchName, token, cancellationToken)
                            .ConfigureAwait(false);
                        remoteDeleted = true;
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
                    {
                        if (logger is not null)
                        {
                            LogDraftPrSkipped(logger, ex, task.Id, ex.Message);
                        }
                    }
                }

                await worktrees.RemoveWorktreeAsync(checkout, task.Id, delivery.BranchName, cancellationToken)
                    .ConfigureAwait(false);
                await worktrees.DeleteLocalBranchAsync(
                    checkout, delivery.BranchName, task.Current.TargetBranch, cancellationToken).ConfigureAwait(false);

                var mergedSha = status.HeadSha ?? delivery.LastCommitSha ?? "";
                var summary = $"Merged PR #{prNumber} into `{task.Current.TargetBranch}`.";
                var mergedRecord = delivery with
                {
                    IsDraft = false,
                    State = "merged",
                    LastCommitSha = mergedSha,
                    DeliveryPhase = "Merged",
                    RemoteBranchDeleted = remoteDeleted,
                    StatusMessage = summary,
                    UpdatedAt = time.GetUtcNow(),
                };
                _ = await stateStore.SaveDeliveryRecordAsync(
                    projectStateId, project, checkout, task.Id, mergedRecord, cancellationToken).ConfigureAwait(false);

                raiseStateChanged(projectStateId, project, task.Id, "Delivery", summary);
                await publishActivity(
                    projectStateId, project, task, AgentActivityRole.Coordinator,
                    AgentActivityEventKind.TaskCompleted, AgentActivityAttention.Informational,
                    summary, cancellationToken).ConfigureAwait(false);
            }
            else if (string.Equals(status.State, "closed", StringComparison.OrdinalIgnoreCase))
            {
                var closedSummary = $"PR #{prNumber} was closed without merging.";
                var closedRecord = delivery with
                {
                    IsDraft = false,
                    State = "closed",
                    DeliveryPhase = "ClosedUnmerged",
                    StatusMessage = closedSummary,
                    UpdatedAt = time.GetUtcNow(),
                };
                _ = await stateStore.SaveDeliveryRecordAsync(
                    projectStateId, project, checkout, task.Id, closedRecord, cancellationToken).ConfigureAwait(false);

                raiseStateChanged(projectStateId, project, task.Id, "Delivery", closedSummary);
            }
        }
    }

    public async Task CleanupCancelledTaskDeliveryAsync(
        Guid projectStateId,
        RepositoryIdentity? project,
        string checkout,
        int taskId,
        string? branchName,
        ITaskRepository store,
        CancellationToken cancellationToken)
    {
        TaskProjectData? data = null;
        PreparedTask? task = null;
        if (project is not null && !string.IsNullOrWhiteSpace(checkout))
        {
            try
            {
                data = await store.ReadAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
                task = data.Tasks.SingleOrDefault(t => t.Id == taskId);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                // Best-effort lookup; always proceed with local worktree cleanup.
            }
        }

        if (project is not null && task is not null && deliveryPublisher is not null)
        {
            var token = await workspace.TryReadProjectTokenAsync(project, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(token))
            {
                if (task.Delivery?.PullRequestNumber is { } prNumber and > 0)
                {
                    try
                    {
                        _ = await deliveryPublisher.CloseUnmergedPullRequestAsync(
                            project,
                            prNumber,
                            $"Closed automatically because Task &{taskId} was cancelled.",
                            token,
                            cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
                    {
                        if (logger is not null)
                        {
                            LogDraftPrSkipped(logger, ex, taskId, ex.Message);
                        }
                    }
                }

                var cancelledBranch = branchName ?? task.Delivery?.BranchName ?? task.WorktreeBranch ?? task.Current.WorktreeBranch;
                if (workspace.ResolveEffectiveDeleteRemoteBranchAfterMerge(project)
                    && !string.IsNullOrWhiteSpace(cancelledBranch)
                    && (task.Delivery?.PullRequestNumber is > 0 || IsPullRequestMode(ResolveDeliveryMode(project, task))))
                {
                    try
                    {
                        await deliveryPublisher.DeleteRemoteBranchAsync(
                            project, cancelledBranch, token, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
                    {
                        if (logger is not null)
                        {
                            LogDraftPrSkipped(logger, ex, taskId, ex.Message);
                        }
                    }
                }

                var assignedIssues = task.Delivery?.AssignedSourceIssueIds;
                var toUnassign = assignedIssues is { Count: > 0, } && data is not null
                    ? assignedIssues
                        .Where(id => !data.Tasks
                            .Where(other => other.Id != taskId && !other.IsArchived)
                            .SelectMany(other => other.Current.Sources.Select(s => s.Source.IssueId))
                            .Contains(id))
                        .ToArray()
                    : Array.Empty<long>();
                if (toUnassign.Length > 0)
                {
                    await TryUnassignSourceIssuesAsync(project, taskId, toUnassign, token, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        var effectiveBranch = branchName ?? task?.Delivery?.BranchName ?? task?.WorktreeBranch ?? task?.Current.WorktreeBranch;
        await worktrees.RemoveWorktreeAsync(checkout, taskId, effectiveBranch, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(effectiveBranch))
        {
            return;
        }

        await worktrees.DeleteLocalBranchAsync(
            checkout, effectiveBranch, task?.Current.TargetBranch, cancellationToken).ConfigureAwait(false);
    }

    public static string ResolveTaskBranchName(PreparedTask task, TaskWorkflowProfile profile, string? plannedBranchName = null)
    {
        var candidate = TaskBranchNamer.SanitizeBranchName(task.Current.WorktreeBranch)
            ?? TaskBranchNamer.SanitizeBranchName(task.WorktreeBranch)
            ?? TaskBranchNamer.SanitizeBranchName(plannedBranchName);
        return candidate ?? TaskBranchNamer.Generate(task.Id, profile, task.Current.Title);
    }

    public static string EnsureExclusiveBranchName(
        string candidateBranch, int taskId, IReadOnlyList<PreparedTask> projectTasks)
    {
        var inUse = projectTasks
            .Where(other => other.Id != taskId && !other.IsArchived)
            .Select(other => other.Delivery?.BranchName ?? other.WorktreeBranch ?? other.Current.WorktreeBranch)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (!inUse.Contains(candidateBranch))
        {
            return candidateBranch;
        }

        var suffix = "-t" + taskId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var maxBase = Math.Max(1, 60 - suffix.Length);
        var trimmed = candidateBranch.Length > maxBase ? candidateBranch[..maxBase].TrimEnd('-') : candidateBranch;
        var disambiguated = trimmed + suffix;
        var counter = 2;
        while (inUse.Contains(disambiguated))
        {
            var altSuffix = "-t" + taskId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "-" + (counter++).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var altBaseLen = Math.Max(1, 60 - altSuffix.Length);
            var altBase = candidateBranch.Length > altBaseLen ? candidateBranch[..altBaseLen].TrimEnd('-') : candidateBranch;
            disambiguated = altBase + altSuffix;
        }

        return disambiguated;
    }

    public static string ShortSha(string sha)
    {
        return sha.Length > 7 ? sha[..7] : sha;
    }

    private async Task TryUnassignSourceIssuesAsync(
        RepositoryIdentity project,
        int taskId,
        long[] toUnassign,
        string token,
        CancellationToken cancellationToken)
    {
        try
        {
            await deliveryPublisher!.UnassignSourceIssuesFromSelfAsync(
                project, toUnassign, token, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            if (logger is not null)
            {
                LogDraftPrSkipped(logger, ex, taskId, ex.Message);
            }
        }
    }

    private static bool IsPullRequestMode(TaskDeliveryMode mode)
    {
        return mode is TaskDeliveryMode.PullRequest
            or TaskDeliveryMode.PullRequestSquashMerge
            or TaskDeliveryMode.PullRequestMerge;
    }

    private TaskDeliveryMode ResolveDeliveryMode(RepositoryIdentity project, PreparedTask task)
    {
        return task.Current.DeliveryMode ?? workspace.ResolveEffectiveDefaultDeliveryMode(project);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped remote Draft PR sync for Task &{TaskId}: {Message}")]
    private static partial void LogDraftPrSkipped(ILogger logger, Exception exception, int taskId, string message);
}