// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowDeliveryExecutor.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;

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

        if (profile == TaskWorkflowProfile.Investigation || effectiveMode != TaskDeliveryMode.PullRequest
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
                UpdatedAt: time.GetUtcNow());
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
                UpdatedAt: time.GetUtcNow());
            return await stateStore.SaveDeliveryRecordAsync(
                projectStateId, project, checkout, task.Id, offlineRecord, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            var draftCommitSha = await worktrees.CreateInitialCommitIfNeededAsync(
                worktreePath, baseCommitSha, $"chore(task-&{task.Id}): initialize workflow branch", cancellationToken)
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
                    task.Delivery?.PullRequestNumber),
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
                time.GetUtcNow());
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
                UpdatedAt: time.GetUtcNow());
            return await stateStore.SaveDeliveryRecordAsync(
                projectStateId, project, checkout, task.Id, fallbackRecord, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task ExecuteDeliveryStageAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        TaskWorktreeHandle worktree,
        PreparedTask task,
        TaskWorkflowRevision workflow,
        TaskWorkflowStage deliveryStage,
        string branchName,
        TaskWorkflowProfile profile,
        CancellationToken cancellationToken)
    {
        var candidateSha = await ResolveHeadShaAsync(worktree.WorktreePath, worktree.BaseCommitSha, cancellationToken)
            .ConfigureAwait(false);
        workflow = await stateStore.AppendAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, deliveryStage.Id,
            new TaskWorkflowAttempt(
                deliveryStage.Attempts.Count + 1,
                TaskWorkflowAttemptState.Running,
                TaskWorkflowActor.Harness,
                time.GetUtcNow(),
                null,
                candidateSha,
                "Finalizing delivery and timing summary.",
                []),
            cancellationToken).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, task.Id, deliveryStage.Title, "Finalizing delivery...");

        var effectiveMode = ResolveDeliveryMode(project, task);
        var diffStat = await worktrees.GetDiffStatAsync(worktree.WorktreePath, worktree.BaseCommitSha, cancellationToken)
            .ConfigureAwait(false);

        var now = time.GetUtcNow();
        var latestAttempt = workflow.Stages.Single(s => s.Id == deliveryStage.Id).Attempts[^1];
        var deliveryElapsed = now > latestAttempt.StartedAt ? (now - latestAttempt.StartedAt).TotalSeconds : 0;
        var totalSeconds = Math.Round(TaskWorkflowTimingSummary.CalculateTotalSeconds(task, workflow.Revision) + deliveryElapsed, 2);

        task = await stateStore.ReloadTaskAsync(projectStateId, project, checkout, task.Id, cancellationToken).ConfigureAwait(false);
        var deliveryBody = TaskWorkflowTimingSummary.BuildDeliveryBody(task, workflow, diffStat);
        var prNumber = task.Delivery?.PullRequestNumber;
        var prUrl = task.Delivery?.PullRequestUrl;
        var prDraft = task.Delivery?.IsDraft ?? true;
        var prState = "Delivered";
        var artifactRef = candidateSha;

        if (profile != TaskWorkflowProfile.Investigation && effectiveMode == TaskDeliveryMode.PullRequest
            && deliveryPublisher is not null)
        {
            var token = await workspace.TryReadProjectTokenAsync(project, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(token))
            {
                try
                {
                    await worktrees.PushBranchAsync(worktree.WorktreePath, branchName, token, project.Provider, cancellationToken)
                        .ConfigureAwait(false);
                    var pr = await deliveryPublisher.EnsureDraftPullRequestAsync(
                        new TaskDraftPullRequestRequest(
                            project,
                            branchName,
                            task.Current.TargetBranch,
                            task.Current.Title,
                            deliveryBody,
                            prNumber),
                        token,
                        cancellationToken).ConfigureAwait(false);
                    prNumber = pr.Number;
                    prUrl = pr.Url;
                    prDraft = pr.IsDraft;
                    prState = pr.State;
                    artifactRef = pr.Url.ToString();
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

        if (profile == TaskWorkflowProfile.Investigation)
        {
            await worktrees.RemoveWorktreeAsync(checkout, task.Id, branchName, cancellationToken).ConfigureAwait(false);
        }

        var record = new TaskDeliveryRecord(
            branchName,
            worktree.WorktreePath,
            effectiveMode,
            prNumber,
            prUrl,
            prDraft,
            prState,
            candidateSha,
            totalSeconds,
            deliveryBody,
            time.GetUtcNow());
        _ = await stateStore.SaveDeliveryRecordAsync(
            projectStateId, project, checkout, task.Id, record, cancellationToken).ConfigureAwait(false);

        var summary = prUrl is not null
            ? $"Delivered Draft PR #{prNumber} ({totalSeconds:0.##}s)."
            : $"Delivered candidate `{ShortSha(candidateSha)}` on `{branchName}` ({totalSeconds:0.##}s).";
        _ = await stateStore.CompleteAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, deliveryStage.Id,
            TaskWorkflowAttemptState.Passed, summary,
            [new(TaskWorkflowEvidenceKind.Verified, summary, artifactRef, candidateSha),],
            null, candidateSha, cancellationToken).ConfigureAwait(false);

        raiseStateChanged(projectStateId, project, task.Id, deliveryStage.Title, summary);
        await publishActivity(
            projectStateId, project, task, AgentActivityRole.Coordinator,
            AgentActivityEventKind.TaskCompleted, AgentActivityAttention.Informational,
            summary, cancellationToken).ConfigureAwait(false);
    }

    public static string ResolveTaskBranchName(PreparedTask task, TaskWorkflowProfile profile, string? plannedBranchName = null)
    {
        var candidate = TaskBranchNamer.SanitizeBranchName(task.Current.WorktreeBranch)
            ?? TaskBranchNamer.SanitizeBranchName(task.WorktreeBranch)
            ?? TaskBranchNamer.SanitizeBranchName(plannedBranchName);
        return candidate ?? TaskBranchNamer.Generate(task.Id, profile, task.Current.Title);
    }

    public static async Task<string> ResolveHeadShaAsync(
        string worktreePath, string fallback, CancellationToken cancellationToken)
    {
        try
        {
            var startInfo = new ProcessStartInfo("git")
            {
                WorkingDirectory = worktreePath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("rev-parse");
            startInfo.ArgumentList.Add("HEAD");
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return fallback;
            }

            var output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode == 0 && !string.IsNullOrWhiteSpace(output) ? output.Trim() : fallback;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            return fallback;
        }
    }

    public static string ShortSha(string sha)
    {
        return sha.Length > 7 ? sha[..7] : sha;
    }

    private TaskDeliveryMode ResolveDeliveryMode(RepositoryIdentity project, PreparedTask task)
    {
        if (task.Current.DeliveryMode is { } explicitMode)
        {
            return explicitMode;
        }

        return workspace.ResolveEffectiveDefaultDeliveryMode(project);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped remote Draft PR sync for Task &{TaskId}: {Message}")]
    private static partial void LogDraftPrSkipped(ILogger logger, Exception exception, int taskId, string message);
}