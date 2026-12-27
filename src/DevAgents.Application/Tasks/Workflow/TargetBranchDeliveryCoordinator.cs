// -----------------------------------------------------------------------
// <copyright file="TargetBranchDeliveryCoordinator.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;

using DevAgents.Agents.Planning;
using DevAgents.Application.Activity;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Workspaces;

using Microsoft.Extensions.Logging;

namespace DevAgents.Application.Tasks;

internal sealed partial class TargetBranchDeliveryCoordinator(
    WorkspaceService workspace,
    ITaskWorktreeManager worktrees,
    ITaskVerificationRunner verifier,
    ITaskDeliveryPublisher? deliveryPublisher,
    TaskWorkflowStateStore stateStore,
    TimeProvider time,
    ILogger? logger,
    Action<Guid, RepositoryIdentity, int, string?, string?> raiseStateChanged,
    Func<Guid, RepositoryIdentity, PreparedTask, AgentActivityRole, AgentActivityEventKind,
        AgentActivityAttention, string?, CancellationToken, Task> publishActivity,
    TimeSpan? checkPollInterval = null)
{
    private readonly ConcurrentDictionary<TargetBranchKey, SemaphoreSlim> _branchGates = [];

    private readonly TimeSpan _checkPollInterval = checkPollInterval ?? TimeSpan.FromSeconds(15);

    public async Task<TaskIntegrationOutcome> IntegrateAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        TaskWorktreeHandle worktree,
        PreparedTask task,
        TaskWorkflowRevision workflow,
        TaskWorkflowStage deliveryStage,
        string branchName,
        TaskWorkflowProfile profile,
        ProjectSetupObservation? setup,
        IReadOnlyList<string> scopePaths,
        CancellationToken cancellationToken)
    {
        if (profile == TaskWorkflowProfile.Investigation)
        {
            return await CompleteInvestigationAsync(
                projectStateId, project, checkout, worktree, task, workflow, deliveryStage, branchName, cancellationToken)
                .ConfigureAwait(false);
        }

        var gate = _branchGates.GetOrAdd(new TargetBranchKey(project, task.Current.TargetBranch), _ => new(1, 1));
        if (gate.CurrentCount == 0)
        {
            raiseStateChanged(
                projectStateId, project, task.Id, deliveryStage.Title,
                $"Queued for integration into `{task.Current.TargetBranch}`...");
        }

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await IntegrateUnderGateAsync(
                projectStateId, project, checkout, worktree, task, workflow, deliveryStage,
                branchName, profile, setup, scopePaths, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<TaskIntegrationOutcome> IntegrateUnderGateAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        TaskWorktreeHandle worktree,
        PreparedTask task,
        TaskWorkflowRevision workflow,
        TaskWorkflowStage deliveryStage,
        string branchName,
        TaskWorkflowProfile profile,
        ProjectSetupObservation? setup,
        IReadOnlyList<string> scopePaths,
        CancellationToken cancellationToken)
    {
        var token = await workspace.TryReadProjectTokenAsync(project, cancellationToken).ConfigureAwait(false);
        var effectiveMode = ResolveDeliveryMode(project, task);
        var deleteRemoteBranch = workspace.ResolveEffectiveDeleteRemoteBranchAfterMerge(project);
        var baseSha = task.Delivery?.BaseCommitSha ?? worktree.BaseCommitSha;

        var finalized = await worktrees.FinalizeCandidateAsync(
            worktree.WorktreePath,
            baseSha,
            $"feat(task-&{task.Id}): {task.Current.Title}",
            cancellationToken).ConfigureAwait(false);
        var candidateSha = finalized.CandidateCommitSha;

        workflow = await stateStore.AppendAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, deliveryStage.Id,
            new TaskWorkflowAttempt(
                deliveryStage.Attempts.Count + 1,
                TaskWorkflowAttemptState.Running,
                TaskWorkflowActor.Harness,
                time.GetUtcNow(),
                null,
                candidateSha,
                $"Integrating into `{task.Current.TargetBranch}` ({effectiveMode}).",
                []),
            cancellationToken).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, task.Id, deliveryStage.Title, $"Integrating into `{task.Current.TargetBranch}`...");

        var currentTargetSha = await worktrees.FetchTargetBranchHeadAsync(
            checkout, task.Current.TargetBranch, token, project.Provider, cancellationToken).ConfigureAwait(false);

        if (!string.Equals(currentTargetSha, baseSha, StringComparison.OrdinalIgnoreCase))
        {
            raiseStateChanged(
                projectStateId, project, task.Id, deliveryStage.Title,
                $"Rebasing onto latest `{task.Current.TargetBranch}`...");

            var rebase = await worktrees.TryRebaseOntoTargetAsync(
                worktree.WorktreePath, baseSha, currentTargetSha, cancellationToken).ConfigureAwait(false);
            if (!rebase.Succeeded)
            {
                var summary = $"Rebase conflict onto `{task.Current.TargetBranch}` ({ShortSha(currentTargetSha)}).";
                _ = await stateStore.CompleteAttemptAsync(
                    projectStateId, project, checkout, task.Id, workflow.Revision, deliveryStage.Id,
                    TaskWorkflowAttemptState.ChangesRequested, summary,
                    [new(TaskWorkflowEvidenceKind.Verified, summary, candidateSha, candidateSha),],
                    null, candidateSha, cancellationToken).ConfigureAwait(false);

                return TaskIntegrationOutcome.BounceBack(
                    IntegrationConflictKind.GitTextConflict,
                    currentTargetSha,
                    baseSha,
                    candidateSha,
                    rebase.ConflictingFiles,
                    rebase.ErrorMessage,
                    rebase.UpstreamSummary,
                    rebase.UpstreamDiff);
            }

            candidateSha = rebase.HeadCommitSha;
            baseSha = currentTargetSha;

            var reverify = await verifier.VerifyAsync(
                new TaskVerificationRequest(
                    projectStateId,
                    worktree.WorktreePath,
                    baseSha,
                    candidateSha,
                    profile,
                    scopePaths,
                    setup?.Configuration.VerificationScript,
                    setup?.VerificationScriptBlobSha,
                    RunScript: profile == TaskWorkflowProfile.CodeTdd
                        || (profile == TaskWorkflowProfile.Documentation
                            && setup?.VerificationScriptPresent == true
                            && !string.IsNullOrWhiteSpace(setup.Configuration.VerificationScript))),
                cancellationToken).ConfigureAwait(false);

            if (!reverify.Passed)
            {
                var digest = reverify.FailureDigest ?? reverify.Summary;
                var summary = $"Post-rebase verification failed on `{ShortSha(baseSha)}`: {digest}";
                _ = await stateStore.CompleteAttemptAsync(
                    projectStateId, project, checkout, task.Id, workflow.Revision, deliveryStage.Id,
                    TaskWorkflowAttemptState.ChangesRequested, summary,
                    [new(TaskWorkflowEvidenceKind.Verified, reverify.Summary, reverify.ArtifactReference, candidateSha),],
                    null, candidateSha, cancellationToken).ConfigureAwait(false);

                return TaskIntegrationOutcome.BounceBack(
                    IntegrationConflictKind.PostRebaseVerificationFailed,
                    baseSha,
                    task.Delivery?.BaseCommitSha ?? worktree.BaseCommitSha,
                    candidateSha,
                    [],
                    digest,
                    rebase.UpstreamSummary,
                    rebase.UpstreamDiff);
            }
        }

        var diffStat = await worktrees.GetDiffStatAsync(worktree.WorktreePath, baseSha, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        var latestAttempt = workflow.Stages.Single(s => s.Id == deliveryStage.Id).Attempts[^1];
        var deliveryElapsed = now > latestAttempt.StartedAt ? (now - latestAttempt.StartedAt).TotalSeconds : 0;
        var totalSeconds = Math.Round(TaskWorkflowTimingSummary.CalculateTotalSeconds(task, workflow.Revision) + deliveryElapsed, 2);

        task = await stateStore.ReloadTaskAsync(projectStateId, project, checkout, task.Id, cancellationToken).ConfigureAwait(false);
        var deliveryBody = TaskWorkflowTimingSummary.BuildDeliveryBody(task, workflow, diffStat);

        if (effectiveMode == TaskDeliveryMode.DirectCommit)
        {
            return await ExecuteDirectCommitAsync(
                projectStateId, project, checkout, worktree, task, workflow, deliveryStage,
                branchName, baseSha, totalSeconds, deliveryBody, token, cancellationToken)
                .ConfigureAwait(false);
        }

        if (deliveryPublisher is null || string.IsNullOrWhiteSpace(token))
        {
            return await SaveOfflineLocalDeliveryAsync(
                projectStateId, project, checkout, worktree, task, workflow, deliveryStage,
                branchName, effectiveMode, baseSha, candidateSha, totalSeconds, deliveryBody, cancellationToken)
                .ConfigureAwait(false);
        }

        await worktrees.PushBranchAsync(
            worktree.WorktreePath, branchName, token, project.Provider, cancellationToken, forceWithLease: true)
            .ConfigureAwait(false);

        var prNumber = task.Delivery?.PullRequestNumber;
        var prUrl = task.Delivery?.PullRequestUrl;
        if (prNumber is not > 0)
        {
            var draft = await deliveryPublisher.EnsureDraftPullRequestAsync(
                new TaskDraftPullRequestRequest(
                    project, branchName, task.Current.TargetBranch, task.Current.Title, deliveryBody, prNumber, AssignToSelf: true),
                token,
                cancellationToken).ConfigureAwait(false);
            prNumber = draft.Number;
            prUrl = draft.Url;
        }

        var ready = await deliveryPublisher.MarkPullRequestReadyAsync(
            new TaskPullRequestReadyRequest(project, prNumber.Value, task.Current.Title, deliveryBody, AssignToSelf: true),
            token,
            cancellationToken).ConfigureAwait(false);
        prNumber = ready.Number;
        prUrl = ready.Url;

        if (effectiveMode == TaskDeliveryMode.PullRequest)
        {
            var record = new TaskDeliveryRecord(
                branchName,
                worktree.WorktreePath,
                effectiveMode,
                prNumber,
                prUrl,
                ready.IsDraft,
                ready.State,
                candidateSha,
                totalSeconds,
                deliveryBody,
                time.GetUtcNow(),
                BaseCommitSha: baseSha,
                DeliveryPhase: "ReadyForReview",
                AssignedSourceIssueIds: task.Delivery?.AssignedSourceIssueIds,
                IntegrationReworkCount: task.Delivery?.IntegrationReworkCount);
            _ = await stateStore.SaveDeliveryRecordAsync(
                projectStateId, project, checkout, task.Id, record, cancellationToken).ConfigureAwait(false);

            var summary = $"PR #{prNumber} is Ready for Review on `{task.Current.TargetBranch}`; awaiting merge.";
            _ = await stateStore.CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, deliveryStage.Id,
                TaskWorkflowAttemptState.NeedsInput, summary,
                [new(TaskWorkflowEvidenceKind.Verified, summary, prUrl.ToString(), candidateSha),],
                null, candidateSha, cancellationToken).ConfigureAwait(false);
            raiseStateChanged(projectStateId, project, task.Id, deliveryStage.Title, summary);
            return TaskIntegrationOutcome.Done();
        }

        return await ExecuteAutoMergePullRequestAsync(
            projectStateId, project, checkout, worktree, task, workflow, deliveryStage,
            branchName, effectiveMode, prNumber.Value, prUrl, baseSha, candidateSha,
            totalSeconds, deliveryBody, deleteRemoteBranch, token, cancellationToken).ConfigureAwait(false);
    }

    private async Task<TaskIntegrationOutcome> ExecuteDirectCommitAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        TaskWorktreeHandle worktree,
        PreparedTask task,
        TaskWorkflowRevision workflow,
        TaskWorkflowStage deliveryStage,
        string branchName,
        string baseSha,
        double totalSeconds,
        string deliveryBody,
        string? token,
        CancellationToken cancellationToken)
    {
        var landedSha = await worktrees.PushDirectToTargetBranchAsync(
            worktree.WorktreePath, checkout, task.Current.TargetBranch, token, project.Provider, cancellationToken)
            .ConfigureAwait(false);

        await worktrees.RemoveWorktreeAsync(checkout, task.Id, branchName, cancellationToken).ConfigureAwait(false);
        await worktrees.DeleteLocalBranchAsync(checkout, branchName, task.Current.TargetBranch, cancellationToken)
            .ConfigureAwait(false);

        var record = new TaskDeliveryRecord(
            branchName,
            worktree.WorktreePath,
            TaskDeliveryMode.DirectCommit,
            IsDraft: false,
            State: "merged",
            LastCommitSha: landedSha,
            TotalDurationSeconds: totalSeconds,
            SummaryMarkdown: deliveryBody,
            UpdatedAt: time.GetUtcNow(),
            BaseCommitSha: baseSha,
            DeliveryPhase: "DeliveredDirect",
            AssignedSourceIssueIds: task.Delivery?.AssignedSourceIssueIds,
            IntegrationReworkCount: task.Delivery?.IntegrationReworkCount);
        _ = await stateStore.SaveDeliveryRecordAsync(
            projectStateId, project, checkout, task.Id, record, cancellationToken).ConfigureAwait(false);

        var summary = $"Committed `{ShortSha(landedSha)}` directly to `{task.Current.TargetBranch}` ({totalSeconds:0.##}s).";
        _ = await stateStore.CompleteAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, deliveryStage.Id,
            TaskWorkflowAttemptState.Passed, summary,
            [new(TaskWorkflowEvidenceKind.Verified, summary, landedSha, landedSha),],
            null, landedSha, cancellationToken).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, task.Id, deliveryStage.Title, summary);
        await publishActivity(
            projectStateId, project, task, AgentActivityRole.Coordinator,
            AgentActivityEventKind.TaskCompleted, AgentActivityAttention.Informational,
            summary, cancellationToken).ConfigureAwait(false);
        return TaskIntegrationOutcome.Done();
    }

    private async Task<TaskIntegrationOutcome> ExecuteAutoMergePullRequestAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        TaskWorktreeHandle worktree,
        PreparedTask task,
        TaskWorkflowRevision workflow,
        TaskWorkflowStage deliveryStage,
        string branchName,
        TaskDeliveryMode mode,
        int prNumber,
        Uri prUrl,
        string baseSha,
        string candidateSha,
        double totalSeconds,
        string deliveryBody,
        bool deleteRemoteBranch,
        string token,
        CancellationToken cancellationToken)
    {
        var rebasedRetryDone = false;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var status = await deliveryPublisher!.GetPullRequestStatusAsync(project, prNumber, token, cancellationToken)
                .ConfigureAwait(false);

            if (status.IsMerged)
            {
                return await FinalizeMergedPullRequestAsync(
                    projectStateId, project, checkout, worktree, task, workflow, deliveryStage,
                    branchName, mode, prNumber, prUrl, baseSha, candidateSha, totalSeconds, deliveryBody,
                    deleteRemoteBranch, alreadyDeletedByMerge: false, token, cancellationToken).ConfigureAwait(false);
            }

            if (string.Equals(status.State, "closed", StringComparison.OrdinalIgnoreCase))
            {
                var closedRecord = new TaskDeliveryRecord(
                    branchName, worktree.WorktreePath, mode, prNumber, prUrl, false, "closed",
                    candidateSha, totalSeconds, deliveryBody, time.GetUtcNow(),
                    BaseCommitSha: baseSha, DeliveryPhase: "ClosedUnmerged",
                    AssignedSourceIssueIds: task.Delivery?.AssignedSourceIssueIds,
                    IntegrationReworkCount: task.Delivery?.IntegrationReworkCount);
                _ = await stateStore.SaveDeliveryRecordAsync(
                    projectStateId, project, checkout, task.Id, closedRecord, cancellationToken).ConfigureAwait(false);
                var closedSummary = $"PR #{prNumber} was closed without merging.";
                _ = await stateStore.CompleteAttemptAsync(
                    projectStateId, project, checkout, task.Id, workflow.Revision, deliveryStage.Id,
                    TaskWorkflowAttemptState.NeedsInput, closedSummary,
                    [new(TaskWorkflowEvidenceKind.Verified, closedSummary, prUrl.ToString(), candidateSha),],
                    null, candidateSha, cancellationToken).ConfigureAwait(false);
                raiseStateChanged(projectStateId, project, task.Id, deliveryStage.Title, closedSummary);
                return TaskIntegrationOutcome.Escalated();
            }

            if (status.ChecksState == TaskPullRequestChecksState.Failed)
            {
                var checkMsg = status.ChecksSummary ?? $"Remote checks failed on PR #{prNumber}.";
                _ = await stateStore.CompleteAttemptAsync(
                    projectStateId, project, checkout, task.Id, workflow.Revision, deliveryStage.Id,
                    TaskWorkflowAttemptState.ChangesRequested, checkMsg,
                    [new(TaskWorkflowEvidenceKind.Verified, checkMsg, prUrl.ToString(), candidateSha),],
                    null, candidateSha, cancellationToken).ConfigureAwait(false);
                return TaskIntegrationOutcome.BounceBack(
                    IntegrationConflictKind.RemoteChecksFailed,
                    baseSha,
                    baseSha,
                    candidateSha,
                    [],
                    checkMsg);
            }

            if (status.ChecksState == TaskPullRequestChecksState.Pending)
            {
                raiseStateChanged(
                    projectStateId, project, task.Id, deliveryStage.Title,
                    $"Waiting for CI checks on PR #{prNumber}...");
                await Task.Delay(_checkPollInterval, time, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var expectedHead = string.IsNullOrWhiteSpace(status.HeadSha) ? candidateSha : status.HeadSha;
            var merge = await deliveryPublisher.MergePullRequestAsync(
                new TaskPullRequestMergeRequest(
                    project,
                    prNumber,
                    mode,
                    expectedHead,
                    CommitTitle: $"{task.Current.Title} (&{task.Id})",
                    DeleteRemoteBranch: deleteRemoteBranch),
                token,
                cancellationToken).ConfigureAwait(false);

            if (merge.Merged)
            {
                return await FinalizeMergedPullRequestAsync(
                    projectStateId, project, checkout, worktree, task, workflow, deliveryStage,
                    branchName, mode, prNumber, prUrl, baseSha, merge.MergeCommitSha ?? candidateSha, totalSeconds, deliveryBody,
                    deleteRemoteBranch, alreadyDeletedByMerge: true, token, cancellationToken).ConfigureAwait(false);
            }

            if (!rebasedRetryDone && merge.HeadMismatchOrConflict)
            {
                rebasedRetryDone = true;
                var latestTarget = await worktrees.FetchTargetBranchHeadAsync(
                    checkout, task.Current.TargetBranch, token, project.Provider, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(latestTarget, baseSha, StringComparison.OrdinalIgnoreCase))
                {
                    var rebase = await worktrees.TryRebaseOntoTargetAsync(
                        worktree.WorktreePath, baseSha, latestTarget, cancellationToken).ConfigureAwait(false);
                    if (!rebase.Succeeded)
                    {
                        var summary = $"Merge conflict on PR #{prNumber} against `{ShortSha(latestTarget)}`.";
                        _ = await stateStore.CompleteAttemptAsync(
                            projectStateId, project, checkout, task.Id, workflow.Revision, deliveryStage.Id,
                            TaskWorkflowAttemptState.ChangesRequested, summary,
                            [new(TaskWorkflowEvidenceKind.Verified, summary, prUrl.ToString(), candidateSha),],
                            null, candidateSha, cancellationToken).ConfigureAwait(false);
                        return TaskIntegrationOutcome.BounceBack(
                            IntegrationConflictKind.GitTextConflict,
                            latestTarget, baseSha, candidateSha, rebase.ConflictingFiles,
                            rebase.ErrorMessage, rebase.UpstreamSummary, rebase.UpstreamDiff);
                    }

                    candidateSha = rebase.HeadCommitSha;
                    baseSha = latestTarget;
                    await worktrees.PushBranchAsync(
                        worktree.WorktreePath, branchName, token, project.Provider, cancellationToken, forceWithLease: true)
                        .ConfigureAwait(false);
                    continue;
                }
            }

            var failMsg = merge.Diagnostic ?? $"Could not merge PR #{prNumber}.";
            _ = await stateStore.CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, deliveryStage.Id,
                TaskWorkflowAttemptState.NeedsInput, failMsg,
                [new(TaskWorkflowEvidenceKind.Verified, failMsg, prUrl.ToString(), candidateSha),],
                null, candidateSha, cancellationToken).ConfigureAwait(false);
            return TaskIntegrationOutcome.Escalated();
        }
    }

    private async Task<TaskIntegrationOutcome> FinalizeMergedPullRequestAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        TaskWorktreeHandle worktree,
        PreparedTask task,
        TaskWorkflowRevision workflow,
        TaskWorkflowStage deliveryStage,
        string branchName,
        TaskDeliveryMode mode,
        int prNumber,
        Uri prUrl,
        string baseSha,
        string finalSha,
        double totalSeconds,
        string deliveryBody,
        bool deleteRemoteBranch,
        bool alreadyDeletedByMerge,
        string token,
        CancellationToken cancellationToken)
    {
        var remoteDeleted = false;
        if (deleteRemoteBranch)
        {
            if (!alreadyDeletedByMerge && deliveryPublisher is not null)
            {
                try
                {
                    await deliveryPublisher.DeleteRemoteBranchAsync(project, branchName, token, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
                {
                    if (logger is not null)
                    {
                        LogRemoteBranchDeleteSkipped(logger, ex, task.Id, branchName, ex.Message);
                    }
                }
            }

            remoteDeleted = true;
        }

        await worktrees.RemoveWorktreeAsync(checkout, task.Id, branchName, cancellationToken).ConfigureAwait(false);
        await worktrees.DeleteLocalBranchAsync(checkout, branchName, task.Current.TargetBranch, cancellationToken)
            .ConfigureAwait(false);

        var record = new TaskDeliveryRecord(
            branchName,
            worktree.WorktreePath,
            mode,
            prNumber,
            prUrl,
            IsDraft: false,
            State: "merged",
            LastCommitSha: finalSha,
            TotalDurationSeconds: totalSeconds,
            SummaryMarkdown: deliveryBody,
            UpdatedAt: time.GetUtcNow(),
            BaseCommitSha: baseSha,
            DeliveryPhase: "Merged",
            AssignedSourceIssueIds: task.Delivery?.AssignedSourceIssueIds,
            IntegrationReworkCount: task.Delivery?.IntegrationReworkCount,
            RemoteBranchDeleted: remoteDeleted);
        _ = await stateStore.SaveDeliveryRecordAsync(
            projectStateId, project, checkout, task.Id, record, cancellationToken).ConfigureAwait(false);

        var summary = $"Merged PR #{prNumber} into `{task.Current.TargetBranch}` ({totalSeconds:0.##}s).";
        _ = await stateStore.CompleteAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, deliveryStage.Id,
            TaskWorkflowAttemptState.Passed, summary,
            [new(TaskWorkflowEvidenceKind.Verified, summary, prUrl.ToString(), finalSha),],
            null, finalSha, cancellationToken).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, task.Id, deliveryStage.Title, summary);
        await publishActivity(
            projectStateId, project, task, AgentActivityRole.Coordinator,
            AgentActivityEventKind.TaskCompleted, AgentActivityAttention.Informational,
            summary, cancellationToken).ConfigureAwait(false);
        return TaskIntegrationOutcome.Done();
    }

    private async Task<TaskIntegrationOutcome> CompleteInvestigationAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        TaskWorktreeHandle worktree,
        PreparedTask task,
        TaskWorkflowRevision workflow,
        TaskWorkflowStage deliveryStage,
        string branchName,
        CancellationToken cancellationToken)
    {
        var sha = await worktrees.ResolveHeadShaAsync(worktree.WorktreePath, worktree.BaseCommitSha, cancellationToken)
            .ConfigureAwait(false);
        var totalSeconds = TaskWorkflowTimingSummary.CalculateTotalSeconds(task, workflow.Revision);
        var body = TaskWorkflowTimingSummary.BuildDeliveryBody(task, workflow);
        await worktrees.RemoveWorktreeAsync(checkout, task.Id, branchName, cancellationToken).ConfigureAwait(false);

        var record = new TaskDeliveryRecord(
            branchName, worktree.WorktreePath, ResolveDeliveryMode(project, task),
            IsDraft: false, State: "Delivered", LastCommitSha: sha, TotalDurationSeconds: totalSeconds,
            SummaryMarkdown: body, UpdatedAt: time.GetUtcNow(), BaseCommitSha: worktree.BaseCommitSha,
            DeliveryPhase: "CompletedInvestigation");
        _ = await stateStore.SaveDeliveryRecordAsync(
            projectStateId, project, checkout, task.Id, record, cancellationToken).ConfigureAwait(false);

        var summary = $"Completed investigation `{ShortSha(sha)}` ({totalSeconds:0.##}s).";
        _ = await stateStore.AppendAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, deliveryStage.Id,
            new TaskWorkflowAttempt(
                deliveryStage.Attempts.Count + 1,
                TaskWorkflowAttemptState.Passed,
                TaskWorkflowActor.Harness,
                time.GetUtcNow(),
                time.GetUtcNow(),
                sha,
                summary,
                [new(TaskWorkflowEvidenceKind.Verified, summary, sha, sha),]),
            cancellationToken).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, task.Id, deliveryStage.Title, summary);
        await publishActivity(
            projectStateId, project, task, AgentActivityRole.Coordinator,
            AgentActivityEventKind.TaskCompleted, AgentActivityAttention.Informational,
            summary, cancellationToken).ConfigureAwait(false);
        return TaskIntegrationOutcome.Done();
    }

    private async Task<TaskIntegrationOutcome> SaveOfflineLocalDeliveryAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        TaskWorktreeHandle worktree,
        PreparedTask task,
        TaskWorkflowRevision workflow,
        TaskWorkflowStage deliveryStage,
        string branchName,
        TaskDeliveryMode effectiveMode,
        string baseSha,
        string candidateSha,
        double totalSeconds,
        string deliveryBody,
        CancellationToken cancellationToken)
    {
        var record = new TaskDeliveryRecord(
            branchName,
            worktree.WorktreePath,
            effectiveMode,
            task.Delivery?.PullRequestNumber,
            task.Delivery?.PullRequestUrl,
            IsDraft: true,
            State: "LocalBranch",
            LastCommitSha: candidateSha,
            TotalDurationSeconds: totalSeconds,
            SummaryMarkdown: deliveryBody,
            UpdatedAt: time.GetUtcNow(),
            BaseCommitSha: baseSha,
            DeliveryPhase: "LocalBranch",
            AssignedSourceIssueIds: task.Delivery?.AssignedSourceIssueIds,
            IntegrationReworkCount: task.Delivery?.IntegrationReworkCount);
        _ = await stateStore.SaveDeliveryRecordAsync(
            projectStateId, project, checkout, task.Id, record, cancellationToken).ConfigureAwait(false);

        var summary = $"Delivered candidate `{ShortSha(candidateSha)}` on local branch `{branchName}` ({totalSeconds:0.##}s).";
        _ = await stateStore.CompleteAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, deliveryStage.Id,
            TaskWorkflowAttemptState.Passed, summary,
            [new(TaskWorkflowEvidenceKind.Verified, summary, candidateSha, candidateSha),],
            null, candidateSha, cancellationToken).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, task.Id, deliveryStage.Title, summary);
        await publishActivity(
            projectStateId, project, task, AgentActivityRole.Coordinator,
            AgentActivityEventKind.TaskCompleted, AgentActivityAttention.Informational,
            summary, cancellationToken).ConfigureAwait(false);
        return TaskIntegrationOutcome.Done();
    }

    private TaskDeliveryMode ResolveDeliveryMode(RepositoryIdentity project, PreparedTask task)
    {
        return task.Current.DeliveryMode ?? workspace.ResolveEffectiveDefaultDeliveryMode(project);
    }

    private static string ShortSha(string sha)
    {
        return sha.Length > 7 ? sha[..7] : sha;
    }

    private readonly record struct TargetBranchKey(RepositoryIdentity Project, string TargetBranch);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to delete remote branch `{BranchName}` for Task &{TaskId}: {Message}")]
    private static partial void LogRemoteBranchDeleteSkipped(
        ILogger logger, Exception exception, int taskId, string branchName, string message);
}