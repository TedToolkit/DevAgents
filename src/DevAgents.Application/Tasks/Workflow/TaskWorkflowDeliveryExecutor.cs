// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowDeliveryExecutor.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Agents;
using DevAgents.Agents.Planning;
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
    ILogger? logger)
{
    internal static Dictionary<long, int> SourceNumbers(WorkspaceService workspace, Guid projectStateId,
        RepositoryIdentity project, PreparedTask task)
    {
        // Task ownership uses provider IDs. Provider URLs and closing keywords require repository-local numbers.
        var ids = task.Current.Sources.Select(source => source.Source.IssueId).ToHashSet();
        var issues = workspace.State.Projects.FirstOrDefault(item => item.Registration.ProjectStateId == projectStateId
            && item.Registration.Identity == project)?.Issues.Issues ?? [];
        return issues.Select(item => item.Issue)
            .Where(issue => ids.Contains(issue.Id) && issue.Number > 0)
            .DistinctBy(issue => issue.Id)
            .ToDictionary(issue => issue.Id, issue => issue.Number);
    }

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

        if (task.DeliveryApprovalRequired == true || profile == TaskWorkflowProfile.Investigation || !IsPullRequestMode(effectiveMode)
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
                DeliveryPhase: TaskDeliveryPhases.IN_PROGRESS);
            if (task.DeliveryApprovalRequired == true && (localRecord.BranchName != branchName
                || localRecord.WorktreePath != worktreePath || (localRecord.ApprovalDefinitionRevision is { } revision
                    && revision != task.Current.Revision)))
            {
                localRecord = localRecord with
                {
                    BranchName = branchName,
                    WorktreePath = worktreePath,
                    BaseCommitSha = baseCommitSha,
                    LastCommitSha = baseCommitSha,
                    ApprovedCommitSha = null,
                    PullRequestNumber = null,
                    PullRequestUrl = null,
                    DeliveryPhase = TaskDeliveryPhases.IN_PROGRESS,
                    ApprovalRequestId = null,
                    ApprovalDefinitionRevision = null,
                    PendingFeedback = null,
                    FeedbackIds = null,
                    FeedbackNotes = null,
                    FeedbackImages = null,
                    Artifacts = null,
                    StatusMessage = null,
                    State = "InProgress",
                };
            }

            return await stateStore.SaveDeliveryRecordAsync(
                projectStateId, project, checkout, task.Id, localRecord, cancellationToken).ConfigureAwait(false);
        }

        if (task.Delivery?.PullRequestNumber is not null || task.Delivery?.PullRequestUrl is not null)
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
                DeliveryPhase: TaskDeliveryPhases.LOCAL_BRANCH);
            return await stateStore.SaveDeliveryRecordAsync(
                projectStateId, project, checkout, task.Id, offlineRecord, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            var identity = new TaskPullRequestIdentity(project, task.Id, branchName, task.Current.TargetBranch, null);
            await deliveryPublisher.VerifyBranchAccessAsync(identity, null, token, cancellationToken).ConfigureAwait(false);

            // This persisted list contains the exact repository numbers acknowledged by the publisher.
            var assignedNumbers = task.Delivery?.AssignedSourceIssueIds;
            var numbers = SourceNumbers(workspace, projectStateId, project, task);
            if (numbers.Count > 0 && assignedNumbers is not { Count: > 0, })
            {
                assignedNumbers = await deliveryPublisher.AssignSourceIssuesToSelfAsync(
                    project, numbers.Values.Select(number => (long)number).Distinct().ToArray(), token, cancellationToken)
                    .ConfigureAwait(false);
            }

            var draftCommitSha = await worktrees.CreateInitialCommitIfNeededAsync(
                worktreePath, baseCommitSha, $"chore(task-&{task.Id}): initialize workflow branch [skip ci]", cancellationToken)
                .ConfigureAwait(false);
            await worktrees.PushBranchAsync(worktreePath, branchName, draftCommitSha, token, project.Provider, cancellationToken)
                .ConfigureAwait(false);
            var workflow = task.WorkflowRevisions?.LastOrDefault(rev => rev.DefinitionRevision == task.Current.Revision);
            var body = workflow is not null
                ? TaskWorkflowTimingSummary.BuildDeliveryBody(task, workflow, issueNumbers: numbers)
                : FormattableString.Invariant($"## Summary\n\nTask `&{task.Id}`\n\n{task.Current.Objective}");
            var pr = await deliveryPublisher.EnsureDraftPullRequestAsync(
                new TaskDraftPullRequestRequest(
                    identity,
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
                DeliveryPhase: TaskDeliveryPhases.DRAFT_CREATED,
                AssignedSourceIssueIds: assignedNumbers);
            if (logger is not null)
            {
                LogDraftPrEnsured(logger, task.Id, pr.Number, branchName);
            }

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
                DeliveryPhase: TaskDeliveryPhases.LOCAL_BRANCH,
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
                && (string.Equals(t.Delivery.DeliveryPhase, TaskDeliveryPhases.READY_FOR_REVIEW, StringComparison.Ordinal)
                    || (string.Equals(t.Delivery.DeliveryPhase, TaskDeliveryPhases.WAITING_FOR_CHECKS, StringComparison.Ordinal)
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
            try
            {
                await gatekeeper.ReconcileOpenPullRequestAsync(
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
        }
    }

    public async Task CleanupCancelledTaskDeliveryAsync(
        Guid projectStateId,
        RepositoryIdentity? project,
        string checkout,
        int taskId,
        string? branchName,
        ITaskRepository store,
        Func<PreparedTask, Task> releaseSession,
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

        if (task is not null)
        {
            await releaseSession(task).ConfigureAwait(false);
        }

        if (project is not null && task is not null && deliveryPublisher is not null)
        {
            var token = await workspace.TryReadProjectTokenAsync(project, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(token))
            {
                var closed = false;
                var cancelledBranch = task.Delivery?.BranchName;
                if (task.Delivery?.PullRequestNumber is { } prNumber and > 0 && !string.IsNullOrWhiteSpace(cancelledBranch))
                {
                    try
                    {
                        var identity = new TaskPullRequestIdentity(
                            project, task.Id, cancelledBranch, task.Current.TargetBranch, task.Delivery.PullRequestUrl);
                        await deliveryPublisher.VerifyBranchAccessAsync(identity, prNumber, token, cancellationToken)
                            .ConfigureAwait(false);
                        closed = await deliveryPublisher.CloseUnmergedPullRequestAsync(
                            identity,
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

                if (closed && !string.IsNullOrWhiteSpace(cancelledBranch)
                    && workspace.ResolveEffectiveDeleteRemoteBranchAfterMerge(project))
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

                if (task.Delivery?.AssignedSourceIssueIds is { Count: > 0, } assigned && data is not null)
                {
                    var shared = data.Tasks.Where(other => other.Id != taskId && !other.IsArchived)
                        .SelectMany(other => other.Current.Sources.Select(source => source.Source.IssueId)).ToHashSet();
                    var numbers = SourceNumbers(workspace, projectStateId, project, task);
                    var unshared = numbers.Where(pair => !shared.Contains(pair.Key))
                        .Select(pair => (long)pair.Value).Intersect(assigned).ToArray();
                    if (unshared.Length > 0)
                    {
                        await TryUnassignSourceIssuesAsync(project, taskId, unshared, token, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }
        }

        var effectiveBranch = task?.Delivery?.BranchName ?? branchName ?? task?.WorktreeBranch ?? task?.Current.WorktreeBranch;
        var removedBranch = await worktrees.RemoveWorktreeAsync(checkout, taskId, effectiveBranch, cancellationToken)
            .ConfigureAwait(false);
        if (removedBranch is null)
        {
            return;
        }

        await worktrees.DeleteLocalBranchAsync(
            checkout, removedBranch, task?.Current.TargetBranch, cancellationToken).ConfigureAwait(false);
    }

    public static string ResolveTaskBranchName(PreparedTask task, TaskWorkflowProfile profile, string? plannedBranchName = null)
    {
        var candidate = task.Delivery?.BranchName
            ?? TaskBranchNamer.SanitizeBranchName(task.Current.WorktreeBranch)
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Task &{TaskId} draft PR #{PullRequestNumber} ensured on branch {Branch}.")]
    private static partial void LogDraftPrEnsured(ILogger logger, int taskId, long pullRequestNumber, string branch);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped remote Draft PR sync for Task &{TaskId}: {Message}")]
    private static partial void LogDraftPrSkipped(ILogger logger, Exception exception, int taskId, string message);
}