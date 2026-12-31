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
    TimeSpan? checkPollInterval = null,
    TimeSpan? maxCiGateWait = null,
    ITaskDeliveryArtifactStore? artifactStore = null)
{
    private readonly TaskWorkflowVerificationExecutor _verification = new(verifier, stateStore, raiseStateChanged);

    private readonly ConcurrentDictionary<TargetBranchKey, SemaphoreSlim> _branchGates = [];

    private readonly ConcurrentDictionary<TargetBranchKey, int> _activeTaskByBranch = [];

    private readonly TimeSpan _checkPollInterval = checkPollInterval ?? TimeSpan.FromSeconds(15);

    private readonly TimeSpan _maxCiGateWait = maxCiGateWait ?? TimeSpan.FromMinutes(15);

    public async Task<TaskIntegrationOutcome> IntegrateAsync(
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
    {
        if (profile == TaskWorkflowProfile.Investigation)
        {
            return await CompleteInvestigationAsync(
                projectStateId, project, checkout, worktree, task, workflow, branchName, cancellationToken)
                .ConfigureAwait(false);
        }

        var key = new TargetBranchKey(project, task.Current.TargetBranch);
        var gate = _branchGates.GetOrAdd(key, _ => new(1, 1));
        if (gate.CurrentCount == 0 && task.DeliveryApprovalRequired != true)
        {
            var holderId = _activeTaskByBranch.TryGetValue(key, out var activeId) && activeId > 0
                ? activeId
                : (int?)null;
            var queueMessage = holderId is { } id
                ? $"Queued for `{task.Current.TargetBranch}` (behind &{id})."
                : $"Queued for `{task.Current.TargetBranch}`...";
            _ = await SaveDeliveryPhaseAsync(
                projectStateId, project, checkout, task, branchName, worktree.WorktreePath,
                EffectiveDeliveryMode(project, task),
                task.Delivery?.BaseCommitSha ?? worktree.BaseCommitSha,
                task.Delivery?.LastCommitSha ?? worktree.BaseCommitSha,
                TaskDeliveryPhases.QUEUED_FOR_INTEGRATION, queueMessage, cancellationToken).ConfigureAwait(false);
            raiseStateChanged(projectStateId, project, task.Id, "Delivery", queueMessage);
        }

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        _activeTaskByBranch[key] = task.Id;
        try
        {
            return await IntegrateUnderGateAsync(
                projectStateId, project, checkout, worktree, task, workflow,
                branchName, profile, setup, scopePaths, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _activeTaskByBranch.TryRemove(new KeyValuePair<TargetBranchKey, int>(key, task.Id));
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
        string branchName,
        TaskWorkflowProfile profile,
        ProjectSetupObservation? setup,
        IReadOnlyList<string> scopePaths,
        CancellationToken cancellationToken)
    {
        var token = await workspace.TryReadProjectTokenAsync(project, cancellationToken).ConfigureAwait(false);
        var effectiveMode = EffectiveDeliveryMode(project, task);
        var deleteRemoteBranch = workspace.ResolveEffectiveDeleteRemoteBranchAfterMerge(project);
        var baseSha = task.Delivery?.BaseCommitSha ?? worktree.BaseCommitSha;

        string? reviewedTree = null;
        if (task.DeliveryApprovalRequired == true)
        {
            var head = await worktrees.ResolveHeadShaAsync(worktree.WorktreePath, "", cancellationToken).ConfigureAwait(false);
            reviewedTree = await worktrees.ReadCleanTreeAsync(worktree.WorktreePath, head, cancellationToken).ConfigureAwait(false);
            if (task.Delivery is not { DeliveryPhase: TaskDeliveryPhases.APPROVED, ApprovalRequestId: not null, } approved
                || approved.ApprovedCommitSha != head || approved.ApprovalDefinitionRevision != task.Current.Revision
                || approved.Mode != effectiveMode || approved.LastCommitSha != head || approved.BranchName != branchName)
            {
                return await AwaitApprovalAsync(projectStateId, project, checkout, task, workflow, worktree, effectiveMode, setup,
                    baseSha, head, null, null, cancellationToken).ConfigureAwait(false);
            }
        }

        var finalized = await worktrees.FinalizeCandidateAsync(
            worktree.WorktreePath,
            baseSha,
            $"feat(task-&{task.Id}): {task.Current.Title}",
            cancellationToken).ConfigureAwait(false);
        var candidateSha = finalized.CandidateCommitSha;

        if (reviewedTree is not null && reviewedTree != await worktrees.ReadCleanTreeAsync(
            worktree.WorktreePath, candidateSha, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Finalization changed the approved tree. Review the candidate again.");
        }

        var integratingMsg = $"Integrating into `{task.Current.TargetBranch}`...";
        task = await SaveDeliveryPhaseAsync(
            projectStateId, project, checkout, task, branchName, worktree.WorktreePath,
            effectiveMode, baseSha, candidateSha, TaskDeliveryPhases.INTEGRATING, integratingMsg, cancellationToken)
            .ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, task.Id, "Delivery", integratingMsg);

        var currentTargetSha = await worktrees.FetchTargetBranchHeadAsync(
            checkout, task.Current.TargetBranch, token, project.Provider, cancellationToken).ConfigureAwait(false);

        if (!string.Equals(currentTargetSha, baseSha, StringComparison.OrdinalIgnoreCase))
        {
            var rebaseMsg = $"Rebasing & verifying onto `{task.Current.TargetBranch}`...";
            raiseStateChanged(projectStateId, project, task.Id, "Delivery", rebaseMsg);

            var (rebasedOk, newBaseSha, newCandidateSha, bounceOutcome) = await RebaseAndVerifyOntoTargetAsync(
                projectStateId, project, checkout, worktree, task, branchName, effectiveMode,
                baseSha, currentTargetSha, candidateSha, profile, setup, scopePaths, cancellationToken)
                .ConfigureAwait(false);
            if (!rebasedOk)
            {
                return bounceOutcome!;
            }

            baseSha = newBaseSha;
            candidateSha = newCandidateSha;
        }

        var diffStat = await worktrees.GetDiffStatAsync(worktree.WorktreePath, baseSha, cancellationToken).ConfigureAwait(false);
        var totalSeconds = TaskWorkflowTimingSummary.CalculateTotalSeconds(task, workflow.Revision);

        task = await stateStore.ReloadTaskAsync(projectStateId, project, checkout, task.Id, cancellationToken).ConfigureAwait(false);
        var body = await DeliveryBodyAsync(projectStateId, project, checkout, task, workflow, cancellationToken, diffStat)
            .ConfigureAwait(false);
        var report = TaskDeliveryReport.FromDiff(totalSeconds, body, diffStat);

        if (effectiveMode == TaskDeliveryMode.DirectCommit)
        {
            return await ExecuteDirectCommitAsync(
                projectStateId, project, checkout, worktree, task,
                branchName, profile, setup, scopePaths, baseSha, candidateSha,
                report, token, cancellationToken)
                .ConfigureAwait(false);
        }

        if (deliveryPublisher is null || string.IsNullOrWhiteSpace(token))
        {
            return await SaveOfflineLocalDeliveryAsync(
                projectStateId, project, checkout, worktree, task,
                branchName, effectiveMode, setup, baseSha, candidateSha, report, cancellationToken)
                .ConfigureAwait(false);
        }

        var prNumber = task.Delivery?.PullRequestNumber;
        var prUrl = task.Delivery?.PullRequestUrl;
        var identity = new TaskPullRequestIdentity(project, task.Id, branchName, task.Current.TargetBranch, prUrl);
        await PushVerifiedBranchAsync(worktree.WorktreePath, identity, prNumber, candidateSha, token, cancellationToken)
            .ConfigureAwait(false);

        if (prNumber is null)
        {
            var draft = await deliveryPublisher.EnsureDraftPullRequestAsync(
                new TaskDraftPullRequestRequest(
                    identity, task.Current.Title, report.Body, AssignToSelf: true),
                token,
                cancellationToken).ConfigureAwait(false);
            prNumber = draft.Number;
            prUrl = draft.Url;
        }

        var ready = await deliveryPublisher.MarkPullRequestReadyAsync(
            new TaskPullRequestReadyRequest(
                identity with { Url = prUrl, }, prNumber.Value, task.Current.Title, report.Body, AssignToSelf: true),
            token,
            cancellationToken).ConfigureAwait(false);
        prNumber = ready.Number;
        prUrl = ready.Url;

        if (effectiveMode == TaskDeliveryMode.PullRequest)
        {
            var readyMsg = $"PR #{prNumber} · Ready for Review on `{task.Current.TargetBranch}`.";
            var artifacts = task.Delivery?.Artifacts ?? await StageArtifactsBestEffortAsync(
                project, checkout, task.Id, setup, worktree.WorktreePath, baseSha, candidateSha, cancellationToken)
                .ConfigureAwait(false);
            var record = new TaskDeliveryRecord(
                branchName, worktree.WorktreePath, effectiveMode, prNumber, prUrl, ready.IsDraft, ready.State,
                LastCommitSha: candidateSha, UpdatedAt: time.GetUtcNow(), BaseCommitSha: baseSha,
                DeliveryPhase: TaskDeliveryPhases.READY_FOR_REVIEW,
                AssignedSourceIssueIds: task.Delivery?.AssignedSourceIssueIds,
                IntegrationReworkCount: task.Delivery?.IntegrationReworkCount,
                Artifacts: artifacts);
            return await SaveDeliveryOutcomeAsync(projectStateId, project, checkout, task, record, report, readyMsg,
                cancellationToken).ConfigureAwait(false);
        }

        return await ExecuteAutoMergePullRequestAsync(
            projectStateId, project, checkout, worktree, task,
            branchName, effectiveMode, profile, setup, scopePaths,
            prNumber.Value, prUrl, baseSha, candidateSha,
            report, deleteRemoteBranch, token, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<TaskIntegrationOutcome> ExecuteDirectCommitAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        TaskWorktreeHandle worktree,
        PreparedTask task,
        string branchName,
        TaskWorkflowProfile profile,
        ProjectSetupObservation? setup,
        IReadOnlyList<string> scopePaths,
        string baseSha,
        string candidateSha,
        TaskDeliveryReport report,
        string? token,
        CancellationToken cancellationToken)
    {
        string landedSha;
        try
        {
            landedSha = await worktrees.PushDirectToTargetBranchAsync(
                worktree.WorktreePath, checkout, task.Current.TargetBranch, candidateSha, token, project.Provider, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            var latestTarget = await worktrees.FetchTargetBranchHeadAsync(
                checkout, task.Current.TargetBranch, token, project.Provider, cancellationToken)
                .ConfigureAwait(false);
            if (string.Equals(latestTarget, baseSha, StringComparison.OrdinalIgnoreCase))
            {
                throw;
            }

            var (rebasedOk, newBaseSha, newCandidateSha, bounceOutcome) = await RebaseAndVerifyOntoTargetAsync(
                projectStateId, project, checkout, worktree, task, branchName, TaskDeliveryMode.DirectCommit,
                baseSha, latestTarget, candidateSha, profile, setup, scopePaths, cancellationToken)
                .ConfigureAwait(false);
            if (!rebasedOk)
            {
                return bounceOutcome!;
            }

            baseSha = newBaseSha;
            candidateSha = newCandidateSha;
            landedSha = await worktrees.PushDirectToTargetBranchAsync(
                worktree.WorktreePath, checkout, task.Current.TargetBranch, candidateSha, token, project.Provider, cancellationToken)
                .ConfigureAwait(false);
        }

        var artifacts = task.Delivery?.Artifacts ?? await StageArtifactsBestEffortAsync(
            project, checkout, task.Id, setup, worktree.WorktreePath, baseSha, landedSha, cancellationToken)
            .ConfigureAwait(false);

        await CleanupAfterDeliveryAsync(checkout, task, branchName, cancellationToken).ConfigureAwait(false);

        var summary = $"Committed `{ShortSha(landedSha)}` directly to `{task.Current.TargetBranch}` ({report.TotalSeconds:0.##}s).";
        var record = new TaskDeliveryRecord(
            branchName, worktree.WorktreePath, TaskDeliveryMode.DirectCommit, IsDraft: false, State: "merged",
            LastCommitSha: landedSha, UpdatedAt: time.GetUtcNow(), BaseCommitSha: baseSha,
            DeliveryPhase: TaskDeliveryPhases.DELIVERED_DIRECT,
            AssignedSourceIssueIds: task.Delivery?.AssignedSourceIssueIds,
            IntegrationReworkCount: task.Delivery?.IntegrationReworkCount,
            Artifacts: artifacts);
        return await SaveDeliveryOutcomeAsync(projectStateId, project, checkout, task, record, report, summary,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task PushVerifiedBranchAsync(
        string worktreePath, TaskPullRequestIdentity identity, int? number, string candidateSha, string token,
        CancellationToken cancellationToken)
    {
        await deliveryPublisher!.VerifyBranchAccessAsync(identity, number, token, cancellationToken).ConfigureAwait(false);
        await worktrees.PushBranchAsync(
            worktreePath, identity.BranchName, candidateSha, token, identity.Project.Provider, cancellationToken, forceWithLease: true)
            .ConfigureAwait(false);
    }

    private async Task<TaskIntegrationOutcome> ExecuteAutoMergePullRequestAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        TaskWorktreeHandle worktree,
        PreparedTask task,
        string branchName,
        TaskDeliveryMode mode,
        TaskWorkflowProfile profile,
        ProjectSetupObservation? setup,
        IReadOnlyList<string> scopePaths,
        int prNumber,
        Uri prUrl,
        string baseSha,
        string candidateSha,
        TaskDeliveryReport report,
        bool deleteRemoteBranch,
        string token,
        CancellationToken cancellationToken)
    {
        var rebasedRetryDone = false;
        var waitStartedAt = time.GetUtcNow();
        var currentPollDelay = _checkPollInterval;
        var maxPollDelay = TimeSpan.FromTicks(
            Math.Min(TimeSpan.FromSeconds(60).Ticks, Math.Max(_checkPollInterval.Ticks * 4, _checkPollInterval.Ticks)));
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var status = await deliveryPublisher!.GetPullRequestStatusAsync(project, prNumber, token, cancellationToken)
                .ConfigureAwait(false);

            if (status.IsMerged)
            {
                return await FinalizeMergedPullRequestAsync(
                    projectStateId, project, checkout, worktree, task,
                    branchName, mode, setup, prNumber, prUrl, baseSha, candidateSha, report,
                    deleteRemoteBranch, alreadyDeletedByMerge: false, token, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (string.Equals(status.State, "closed", StringComparison.OrdinalIgnoreCase))
            {
                await SaveClosedUnmergedAsync(
                    projectStateId, project, checkout, task, branchName, worktree.WorktreePath,
                    mode, prNumber, prUrl, baseSha, candidateSha, report, cancellationToken)
                    .ConfigureAwait(false);
                return TaskIntegrationOutcome.Escalated();
            }

            if (status.IsDraft)
            {
                var draftMsg = $"PR #{prNumber} is still marked as Draft and cannot be auto-merged.";
                _ = await SaveDeliveryPhaseAsync(
                    projectStateId, project, checkout, task, branchName, worktree.WorktreePath,
                    mode, baseSha, candidateSha, TaskDeliveryPhases.MERGE_BLOCKED, draftMsg, cancellationToken, prNumber, prUrl)
                    .ConfigureAwait(false);
                raiseStateChanged(projectStateId, project, task.Id, "Delivery", draftMsg);
                return TaskIntegrationOutcome.Escalated();
            }

            if (status.ChecksState == TaskPullRequestChecksState.Failed)
            {
                var checkMsg = status.ChecksSummary ?? $"Remote checks failed on PR #{prNumber}.";
                _ = await SaveDeliveryPhaseAsync(
                    projectStateId, project, checkout, task, branchName, worktree.WorktreePath,
                    mode, baseSha, candidateSha, TaskDeliveryPhases.CONFLICT_REWORK, checkMsg, cancellationToken, prNumber, prUrl)
                    .ConfigureAwait(false);
                raiseStateChanged(projectStateId, project, task.Id, "Delivery", checkMsg);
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
                if (time.GetUtcNow() - waitStartedAt >= _maxCiGateWait)
                {
                    var yieldMsg = $"PR #{prNumber} · CI still running; yielded branch queue so other tasks can proceed.";
                    _ = await SaveDeliveryPhaseAsync(
                        projectStateId, project, checkout, task, branchName, worktree.WorktreePath,
                        mode, baseSha, candidateSha, TaskDeliveryPhases.WAITING_FOR_CHECKS, yieldMsg, cancellationToken, prNumber, prUrl)
                        .ConfigureAwait(false);
                    raiseStateChanged(projectStateId, project, task.Id, "Delivery", yieldMsg);
                    return TaskIntegrationOutcome.Deferred();
                }

                var waitMsg = $"PR #{prNumber} · Waiting for CI checks...";
                if (!string.Equals(task.Delivery?.DeliveryPhase, TaskDeliveryPhases.WAITING_FOR_CHECKS, StringComparison.Ordinal))
                {
                    task = await SaveDeliveryPhaseAsync(
                        projectStateId, project, checkout, task, branchName, worktree.WorktreePath,
                        mode, baseSha, candidateSha, TaskDeliveryPhases.WAITING_FOR_CHECKS, waitMsg, cancellationToken, prNumber, prUrl)
                        .ConfigureAwait(false);
                    raiseStateChanged(projectStateId, project, task.Id, "Delivery", waitMsg);
                }

                await Task.Delay(currentPollDelay, time, cancellationToken).ConfigureAwait(false);
                var nextTicks = Math.Min(maxPollDelay.Ticks, Math.Max(currentPollDelay.Ticks + 1, currentPollDelay.Ticks * 2));
                currentPollDelay = TimeSpan.FromTicks(nextTicks);
                continue;
            }

            if (status.Mergeable == false && !rebasedRetryDone)
            {
                rebasedRetryDone = true;
                var latestTarget = await worktrees.FetchTargetBranchHeadAsync(
                    checkout, task.Current.TargetBranch, token, project.Provider, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(latestTarget, baseSha, StringComparison.OrdinalIgnoreCase))
                {
                    var (rebasedOk, newBaseSha, newCandidateSha, bounceOutcome) = await RebaseAndVerifyOntoTargetAsync(
                        projectStateId, project, checkout, worktree, task, branchName, mode,
                        baseSha, latestTarget, candidateSha, profile, setup, scopePaths, cancellationToken, prNumber, prUrl)
                        .ConfigureAwait(false);
                    if (!rebasedOk)
                    {
                        return bounceOutcome!;
                    }

                    baseSha = newBaseSha;
                    candidateSha = newCandidateSha;
                    await PushVerifiedBranchAsync(
                        worktree.WorktreePath, new(project, task.Id, branchName, task.Current.TargetBranch, prUrl),
                        prNumber, candidateSha, token, cancellationToken).ConfigureAwait(false);
                    continue;
                }
            }

            var expectedHead = string.IsNullOrWhiteSpace(candidateSha) ? status.HeadSha ?? "" : candidateSha;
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
                    projectStateId, project, checkout, worktree, task,
                    branchName, mode, setup, prNumber, prUrl, baseSha, merge.MergeCommitSha ?? candidateSha, report,
                    deleteRemoteBranch, alreadyDeletedByMerge: true, token, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!rebasedRetryDone && merge.HeadMismatchOrConflict)
            {
                rebasedRetryDone = true;
                var latestTarget = await worktrees.FetchTargetBranchHeadAsync(
                    checkout, task.Current.TargetBranch, token, project.Provider, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(latestTarget, baseSha, StringComparison.OrdinalIgnoreCase))
                {
                    var (rebasedOk, newBaseSha, newCandidateSha, bounceOutcome) = await RebaseAndVerifyOntoTargetAsync(
                        projectStateId, project, checkout, worktree, task, branchName, mode,
                        baseSha, latestTarget, candidateSha, profile, setup, scopePaths, cancellationToken, prNumber, prUrl)
                        .ConfigureAwait(false);
                    if (!rebasedOk)
                    {
                        return bounceOutcome!;
                    }

                    baseSha = newBaseSha;
                    candidateSha = newCandidateSha;
                    await PushVerifiedBranchAsync(
                        worktree.WorktreePath, new(project, task.Id, branchName, task.Current.TargetBranch, prUrl),
                        prNumber, candidateSha, token, cancellationToken).ConfigureAwait(false);
                    continue;
                }
            }

            var failMsg = merge.Diagnostic ?? $"Could not merge PR #{prNumber}.";
            _ = await SaveDeliveryPhaseAsync(
                projectStateId, project, checkout, task, branchName, worktree.WorktreePath,
                mode, baseSha, candidateSha, TaskDeliveryPhases.MERGE_BLOCKED, failMsg, cancellationToken, prNumber, prUrl)
                .ConfigureAwait(false);
            raiseStateChanged(projectStateId, project, task.Id, "Delivery", failMsg);
            return TaskIntegrationOutcome.Escalated();
        }
    }

#pragma warning disable RCS1231
    public async Task ReconcileOpenPullRequestAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        PreparedTask task,
        string token,
        bool deleteRemoteBranch,
        CancellationToken cancellationToken)
#pragma warning restore RCS1231
    {
        if (deliveryPublisher is null || task.Delivery is not { PullRequestNumber: > 0, } delivery)
        {
            return;
        }

        var prNumber = delivery.PullRequestNumber.Value;
        var status = await deliveryPublisher.GetPullRequestStatusAsync(project, prNumber, token, cancellationToken)
            .ConfigureAwait(false);

        var worktree = new TaskWorktreeHandle(
            checkout, delivery.WorktreePath, delivery.BranchName, delivery.BaseCommitSha ?? "", Reused: true);
        var prUrl = delivery.PullRequestUrl ?? new($"https://example.invalid/pr/{prNumber}");
        var baseSha = delivery.BaseCommitSha ?? "";
        var lastSha = status.HeadSha ?? delivery.LastCommitSha ?? "";
        var report = TaskDeliveryReport.FromRecord(delivery);

        if (status.IsMerged)
        {
            _ = await FinalizeMergedPullRequestAsync(
                projectStateId, project, checkout, worktree, task,
                delivery.BranchName, delivery.Mode, null, prNumber, prUrl,
                baseSha, lastSha, report,
                deleteRemoteBranch, alreadyDeletedByMerge: false, token, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (string.Equals(status.State, "closed", StringComparison.OrdinalIgnoreCase))
        {
            await SaveClosedUnmergedAsync(
                projectStateId, project, checkout, task, delivery.BranchName, delivery.WorktreePath,
                delivery.Mode, prNumber, prUrl, baseSha, delivery.LastCommitSha ?? "",
                report, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!string.Equals(delivery.DeliveryPhase, TaskDeliveryPhases.WAITING_FOR_CHECKS, StringComparison.Ordinal))
        {
            return;
        }

        if (status.ChecksState == TaskPullRequestChecksState.Pending)
        {
            return;
        }

        if (status.ChecksState == TaskPullRequestChecksState.Failed)
        {
            var failedSummary = status.ChecksSummary ?? $"Remote checks failed on PR #{prNumber}.";
            _ = await stateStore.SaveDeliveryRecordAsync(
                projectStateId, project, checkout, task.Id,
                delivery with
                {
                    DeliveryPhase = TaskDeliveryPhases.MERGE_BLOCKED,
                    StatusMessage = failedSummary,
                    UpdatedAt = time.GetUtcNow(),
                },
                cancellationToken).ConfigureAwait(false);
            raiseStateChanged(projectStateId, project, task.Id, "Delivery", failedSummary);
            return;
        }

        var key = new TargetBranchKey(project, task.Current.TargetBranch);
        var gate = _branchGates.GetOrAdd(key, _ => new(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        _activeTaskByBranch[key] = task.Id;
        try
        {
            var latestStatus = await deliveryPublisher.GetPullRequestStatusAsync(project, prNumber, token, cancellationToken)
                .ConfigureAwait(false);
            if (latestStatus.IsMerged)
            {
                _ = await FinalizeMergedPullRequestAsync(
                    projectStateId, project, checkout, worktree, task,
                    delivery.BranchName, delivery.Mode, null, prNumber, prUrl,
                    baseSha, latestStatus.HeadSha ?? delivery.LastCommitSha ?? "",
                    report, deleteRemoteBranch, alreadyDeletedByMerge: false, token, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (latestStatus.ChecksState is TaskPullRequestChecksState.Pending or TaskPullRequestChecksState.Failed)
            {
                return;
            }

            var expectedHead = string.IsNullOrWhiteSpace(delivery.LastCommitSha)
                ? latestStatus.HeadSha ?? ""
                : delivery.LastCommitSha;
            var merge = await deliveryPublisher.MergePullRequestAsync(
                new TaskPullRequestMergeRequest(
                    project,
                    prNumber,
                    delivery.Mode,
                    expectedHead,
                    CommitTitle: $"{task.Current.Title} (&{task.Id})",
                    DeleteRemoteBranch: deleteRemoteBranch),
                token,
                cancellationToken).ConfigureAwait(false);

            if (merge.Merged)
            {
                _ = await FinalizeMergedPullRequestAsync(
                    projectStateId, project, checkout, worktree, task,
                    delivery.BranchName, delivery.Mode, null, prNumber, prUrl,
                    baseSha, merge.MergeCommitSha ?? expectedHead,
                    report, deleteRemoteBranch, alreadyDeletedByMerge: true, token, cancellationToken).ConfigureAwait(false);
                return;
            }

            var blockedMsg = merge.Diagnostic ?? $"Could not merge PR #{prNumber} after checks completed.";
            _ = await stateStore.SaveDeliveryRecordAsync(
                projectStateId, project, checkout, task.Id,
                delivery with
                {
                    DeliveryPhase = TaskDeliveryPhases.MERGE_BLOCKED,
                    StatusMessage = blockedMsg,
                    UpdatedAt = time.GetUtcNow(),
                },
                cancellationToken).ConfigureAwait(false);
            raiseStateChanged(projectStateId, project, task.Id, "Delivery", blockedMsg);
        }
        finally
        {
            _activeTaskByBranch.TryRemove(new KeyValuePair<TargetBranchKey, int>(key, task.Id));
            gate.Release();
        }
    }

    private async Task SaveClosedUnmergedAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        PreparedTask task,
        string branchName,
        string worktreePath,
        TaskDeliveryMode mode,
        int prNumber,
        Uri prUrl,
        string baseSha,
        string candidateSha,
        TaskDeliveryReport report,
        CancellationToken cancellationToken)
    {
        var closedSummary = $"PR #{prNumber} was closed without merging.";
        var closedRecord = new TaskDeliveryRecord(
            branchName, worktreePath, mode, prNumber, prUrl, false, "closed",
            candidateSha, report.TotalSeconds, report.Body, time.GetUtcNow(),
            BaseCommitSha: baseSha, DeliveryPhase: TaskDeliveryPhases.CLOSED_UNMERGED,
            AssignedSourceIssueIds: task.Delivery?.AssignedSourceIssueIds,
            IntegrationReworkCount: task.Delivery?.IntegrationReworkCount,
            StatusMessage: closedSummary);
        _ = await stateStore.SaveDeliveryRecordAsync(
            projectStateId, project, checkout, task.Id, closedRecord, cancellationToken).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, task.Id, "Delivery", closedSummary);
    }

#pragma warning disable RCS1231
    private async Task<(bool Succeeded, string BaseSha, string CandidateSha, TaskIntegrationOutcome? BounceOutcome)>
        RebaseAndVerifyOntoTargetAsync(
            Guid projectStateId,
            RepositoryIdentity project,
            string checkout,
            TaskWorktreeHandle worktree,
            PreparedTask task,
            string branchName,
            TaskDeliveryMode effectiveMode,
            string oldBaseSha,
            string targetSha,
            string candidateSha,
            TaskWorkflowProfile profile,
            ProjectSetupObservation? setup,
            IReadOnlyList<string> scopePaths,
            CancellationToken cancellationToken,
            int? prNumber = null,
            Uri? prUrl = null)
#pragma warning restore RCS1231
    {
        var rebase = await worktrees.TryRebaseOntoTargetAsync(
            worktree.WorktreePath, oldBaseSha, targetSha, cancellationToken).ConfigureAwait(false);
        if (!rebase.Succeeded)
        {
            var summary = $"Rebase conflict onto `{task.Current.TargetBranch}` ({ShortSha(targetSha)}).";
            _ = await SaveDeliveryPhaseAsync(
                projectStateId, project, checkout, task, branchName, worktree.WorktreePath,
                effectiveMode, oldBaseSha, candidateSha, TaskDeliveryPhases.CONFLICT_REWORK, summary, cancellationToken, prNumber, prUrl)
                .ConfigureAwait(false);
            raiseStateChanged(projectStateId, project, task.Id, "Delivery", summary);

            return (false, oldBaseSha, candidateSha, TaskIntegrationOutcome.BounceBack(
                IntegrationConflictKind.GitTextConflict,
                targetSha,
                oldBaseSha,
                candidateSha,
                rebase.ConflictingFiles,
                rebase.ErrorMessage,
                rebase.UpstreamSummary,
                rebase.UpstreamDiff));
        }

        var nextCandidateSha = rebase.HeadCommitSha;
        var workflow = task.WorkflowRevisions is { Count: > 0, } revisions
            ? revisions[^1]
            : throw new WorkflowAttemptException($"Task {task.Id} has no workflow for post-rebase verification.");
        var (verifiedWorkflow, reverify) = await _verification.ExecuteAsync(
            projectStateId, project, checkout, task.Id, workflow,
            new TaskVerificationRequest(
                projectStateId,
                worktree.WorktreePath,
                targetSha,
                nextCandidateSha,
                profile,
                scopePaths,
                setup?.VerificationScriptPath,
                setup?.VerificationScriptBlobSha,
                RunScript: profile == TaskWorkflowProfile.CodeTdd
                    || (profile == TaskWorkflowProfile.Documentation
                        && setup?.VerificationScriptPresent == true
                        && !string.IsNullOrWhiteSpace(setup.VerificationScriptPath)),
                DeliveryArtifactsDirectory: artifactStore?.PrepareVerificationDirectory(checkout, task.Id)),
            cancellationToken).ConfigureAwait(false);

        if (!reverify.Passed)
        {
            var digest = reverify.FailureDigest ?? reverify.Summary;
            var summary = $"Post-rebase verification failed on `{ShortSha(targetSha)}`: {digest}";
            var originalBase = task.Delivery?.BaseCommitSha ?? worktree.BaseCommitSha;
            _ = await SaveDeliveryPhaseAsync(
                projectStateId, project, checkout, task, branchName, worktree.WorktreePath,
                effectiveMode, originalBase, nextCandidateSha,
                TaskDeliveryPhases.CONFLICT_REWORK, summary, cancellationToken, prNumber, prUrl).ConfigureAwait(false);
            raiseStateChanged(projectStateId, project, task.Id, "Delivery", summary);

            return (false, targetSha, nextCandidateSha, TaskIntegrationOutcome.BounceBack(
                IntegrationConflictKind.PostRebaseVerificationFailed,
                targetSha,
                originalBase,
                nextCandidateSha,
                [],
                digest,
                rebase.UpstreamSummary,
                rebase.UpstreamDiff));
        }

        if (task.DeliveryApprovalRequired == true)
        {
            var pending = await AwaitApprovalAsync(projectStateId, project, checkout, task, verifiedWorkflow, worktree,
                effectiveMode, setup, targetSha, nextCandidateSha, prNumber, prUrl, cancellationToken).ConfigureAwait(false);
            return (false, targetSha, nextCandidateSha, pending);
        }

        return (true, targetSha, nextCandidateSha, null);
    }

    private async Task<TaskIntegrationOutcome> FinalizeMergedPullRequestAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        TaskWorktreeHandle worktree,
        PreparedTask task,
        string branchName,
        TaskDeliveryMode mode,
        ProjectSetupObservation? setup,
        int prNumber,
        Uri prUrl,
        string baseSha,
        string finalSha,
        TaskDeliveryReport report,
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

        var artifacts = task.Delivery?.Artifacts;
        if (artifacts?.CandidateSha != finalSha)
        {
            artifacts = null;
        }

        // A provider merge can create a different tree. Never label the local build with an unseen remote commit.
        if (artifacts is null && Directory.Exists(worktree.WorktreePath)
            && await worktrees.ResolveHeadShaAsync(worktree.WorktreePath, "", cancellationToken).ConfigureAwait(false) == finalSha)
        {
            artifacts = await StageArtifactsBestEffortAsync(
                project, checkout, task.Id, setup, worktree.WorktreePath, baseSha, finalSha, cancellationToken)
                .ConfigureAwait(false);
        }

        await CleanupAfterDeliveryAsync(checkout, task, branchName, cancellationToken).ConfigureAwait(false);

        var summary = $"Merged PR #{prNumber} into `{task.Current.TargetBranch}` ({report.TotalSeconds:0.##}s).";
        var record = new TaskDeliveryRecord(
            branchName, worktree.WorktreePath, mode, prNumber, prUrl, IsDraft: false, State: "merged",
            LastCommitSha: finalSha, UpdatedAt: time.GetUtcNow(), BaseCommitSha: baseSha,
            DeliveryPhase: TaskDeliveryPhases.MERGED,
            AssignedSourceIssueIds: task.Delivery?.AssignedSourceIssueIds,
            IntegrationReworkCount: task.Delivery?.IntegrationReworkCount,
            RemoteBranchDeleted: remoteDeleted, Artifacts: artifacts);
        return await SaveDeliveryOutcomeAsync(projectStateId, project, checkout, task, record, report, summary,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task CleanupAfterDeliveryAsync(
        string checkout, PreparedTask task, string branchName, CancellationToken cancellationToken)
    {
        try
        {
            var writer = await worktrees.RemoveWorktreeAsync(checkout, task.Id, branchName, cancellationToken).ConfigureAwait(false);
            if (writer is not null)
            {
                await worktrees.DeleteLocalBranchAsync(checkout, writer, task.Current.TargetBranch, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // Packaging can invalidate ownership evidence after delivery has already succeeded.
            if (logger is not null)
            {
                LogWorktreeCleanupFailed(logger, ex, task.Id);
            }
        }
    }

    private async Task<string> DeliveryBodyAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        PreparedTask task, TaskWorkflowRevision workflow, CancellationToken cancellationToken, string? diff = null)
    {
        var sources = await stateStore.DeliverySourcesAsync(projectStateId, project, checkout, task, cancellationToken)
            .ConfigureAwait(false);
        return TaskWorkflowTimingSummary.BuildDeliveryBody(task, workflow, diff, sources.Numbers, sources.Closing);
    }

    private async Task<TaskIntegrationOutcome> CompleteInvestigationAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        TaskWorktreeHandle worktree,
        PreparedTask task,
        TaskWorkflowRevision workflow,
        string branchName,
        CancellationToken cancellationToken)
    {
        var sha = await worktrees.ResolveHeadShaAsync(worktree.WorktreePath, worktree.BaseCommitSha, cancellationToken)
            .ConfigureAwait(false);
        var totalSeconds = TaskWorkflowTimingSummary.CalculateTotalSeconds(task, workflow.Revision);
        var body = await DeliveryBodyAsync(projectStateId, project, checkout, task, workflow, cancellationToken)
            .ConfigureAwait(false);
        var report = new TaskDeliveryReport(totalSeconds, body);
        var artifacts = await StageArtifactsBestEffortAsync(
            project, checkout, task.Id, null, worktree.WorktreePath, worktree.BaseCommitSha, sha, cancellationToken)
            .ConfigureAwait(false);
        await CleanupAfterDeliveryAsync(checkout, task, branchName, cancellationToken).ConfigureAwait(false);

        var summary = $"Completed investigation `{ShortSha(sha)}` ({report.TotalSeconds:0.##}s).";
        var record = new TaskDeliveryRecord(
            branchName, worktree.WorktreePath, EffectiveDeliveryMode(project, task), IsDraft: false, State: "Delivered",
            LastCommitSha: sha, UpdatedAt: time.GetUtcNow(), BaseCommitSha: worktree.BaseCommitSha,
            DeliveryPhase: TaskDeliveryPhases.COMPLETED_INVESTIGATION, Artifacts: artifacts);
        return await SaveDeliveryOutcomeAsync(projectStateId, project, checkout, task, record, report, summary,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<TaskIntegrationOutcome> SaveOfflineLocalDeliveryAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        TaskWorktreeHandle worktree,
        PreparedTask task,
        string branchName,
        TaskDeliveryMode effectiveMode,
        ProjectSetupObservation? setup,
        string baseSha,
        string candidateSha,
        TaskDeliveryReport report,
        CancellationToken cancellationToken)
    {
        var summary = $"Delivered candidate `{ShortSha(candidateSha)}` on local branch `{branchName}` ({report.TotalSeconds:0.##}s).";
        var artifacts = task.Delivery?.Artifacts ?? await StageArtifactsBestEffortAsync(
            project, checkout, task.Id, setup, worktree.WorktreePath, baseSha, candidateSha, cancellationToken)
            .ConfigureAwait(false);
        var record = new TaskDeliveryRecord(
            branchName, worktree.WorktreePath, effectiveMode, task.Delivery?.PullRequestNumber, task.Delivery?.PullRequestUrl,
            IsDraft: true, State: "LocalBranch", LastCommitSha: candidateSha, UpdatedAt: time.GetUtcNow(), BaseCommitSha: baseSha,
            DeliveryPhase: TaskDeliveryPhases.DELIVERED_LOCAL,
            AssignedSourceIssueIds: task.Delivery?.AssignedSourceIssueIds,
            IntegrationReworkCount: task.Delivery?.IntegrationReworkCount,
            Artifacts: artifacts);
        return await SaveDeliveryOutcomeAsync(projectStateId, project, checkout, task, record, report, summary,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<TaskIntegrationOutcome> SaveDeliveryOutcomeAsync(
        Guid projectStateId, RepositoryIdentity project, string checkout, PreparedTask task, TaskDeliveryRecord record,
        TaskDeliveryReport report, string summary, CancellationToken cancellationToken)
    {
        _ = await stateStore.SaveDeliveryRecordAsync(
            projectStateId, project, checkout, task.Id, report.ApplyTo(record, task, summary), cancellationToken).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, task.Id, "Delivery", summary);

        // A ready PR still awaits the observer's merge confirmation.
        if (record.DeliveryPhase != TaskDeliveryPhases.READY_FOR_REVIEW)
        {
            await publishActivity(
                projectStateId, project, task, AgentActivityRole.Coordinator,
                AgentActivityEventKind.TaskCompleted, AgentActivityAttention.Informational,
                summary, cancellationToken).ConfigureAwait(false);
        }

        return TaskIntegrationOutcome.Done();
    }

#pragma warning disable RCS1231
    private Task<PreparedTask> SaveDeliveryPhaseAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        PreparedTask task,
        string branchName,
        string worktreePath,
        TaskDeliveryMode mode,
        string baseSha,
        string candidateSha,
        string phase,
        string statusMessage,
        CancellationToken cancellationToken,
        int? prNumber = null,
        Uri? prUrl = null)
    {
        var existing = task.Delivery;
        var artifacts = existing?.Artifacts;
        if (phase == TaskDeliveryPhases.INTEGRATING && existing?.ApprovedCommitSha is { } approved
            && artifacts?.CandidateSha == approved)
        {
            // Finalization above verified identical Git trees before carrying the reviewed bundle forward.
            artifacts = artifacts with { StagedCommitSha = artifacts.StagedCommitSha ?? approved, CandidateSha = candidateSha, };
        }
        else if (phase == TaskDeliveryPhases.CONFLICT_REWORK || artifacts?.CandidateSha != candidateSha)
        {
            artifacts = null;
        }

        var updated = new TaskDeliveryRecord(
            branchName,
            worktreePath,
            mode,
            prNumber ?? existing?.PullRequestNumber,
            prUrl ?? existing?.PullRequestUrl,
            existing?.IsDraft ?? true,
            existing?.State ?? "InProgress",
            candidateSha,
            existing?.TotalDurationSeconds ?? 0,
            existing?.SummaryMarkdown,
            time.GetUtcNow(),
            BaseCommitSha: baseSha,
            DeliveryPhase: phase,
            AssignedSourceIssueIds: existing?.AssignedSourceIssueIds,
            IntegrationReworkCount: existing?.IntegrationReworkCount,
            RemoteBranchDeleted: existing?.RemoteBranchDeleted,
            StatusMessage: statusMessage,
            Artifacts: artifacts);
        return stateStore.SaveDeliveryRecordAsync(
            projectStateId, project, checkout, task.Id, updated, cancellationToken);
    }
#pragma warning restore RCS1231

    private TaskDeliveryMode EffectiveDeliveryMode(RepositoryIdentity project, PreparedTask task)
    {
        return task.Current.DeliveryMode ?? workspace.ResolveEffectiveDefaultDeliveryMode(project);
    }

    private async Task<TaskIntegrationOutcome> AwaitApprovalAsync(
        Guid projectStateId, RepositoryIdentity project, string checkout, PreparedTask task, TaskWorkflowRevision workflow,
        TaskWorktreeHandle worktree, TaskDeliveryMode mode, ProjectSetupObservation? setup, string baseSha, string head,
        int? prNumber, Uri? prUrl,
        CancellationToken cancellationToken)
    {
        var diff = await worktrees.GetDiffStatAsync(worktree.WorktreePath, baseSha, cancellationToken).ConfigureAwait(false);
        var artifacts = await StageArtifactsBestEffortAsync(
            project, checkout, task.Id, setup, worktree.WorktreePath, baseSha, head, cancellationToken).ConfigureAwait(false);
        task = TaskWorkflowStateStore.ReplaceWorkflowRevision(task, workflow);
        var body = await DeliveryBodyAsync(projectStateId, project, checkout, task, workflow, cancellationToken, diff)
            .ConfigureAwait(false);
        var report = TaskDeliveryReport.FromDiff(TaskWorkflowTimingSummary.CalculateTotalSeconds(task), body, diff);
        const string message = "Awaiting your approval";
        var pending = task.Delivery! with
        {
            Mode = mode,
            PullRequestNumber = prNumber ?? task.Delivery.PullRequestNumber,
            PullRequestUrl = prUrl ?? task.Delivery.PullRequestUrl,
            DeliveryPhase = TaskDeliveryPhases.AWAITING_APPROVAL,
            BranchName = worktree.BranchName,
            WorktreePath = worktree.WorktreePath,
            ApprovedCommitSha = null,
            ApprovalRequestId = Guid.NewGuid(),
            PendingFeedback = null,
            FeedbackIds = null,
            FeedbackNotes = null,
            FeedbackImages = null,
            ApprovalDefinitionRevision = task.Current.Revision,
            BaseCommitSha = baseSha,
            LastCommitSha = head,
            StatusMessage = message,
            State = message,
            UpdatedAt = time.GetUtcNow(),
            TotalDurationSeconds = report.TotalSeconds,
            SummaryMarkdown = report.Body,
            DeliveryTakeaway = string.Join("\n", workflow.Slices
                .SelectMany(slice => slice.Stages)
                .Where(stage => stage.Kind == TaskWorkflowStageKind.Implementation && TaskWorkflowStateStore.IsStagePassed(stage))
                .Select(stage => stage.Attempts[^1].Summary)
                .Where(summary => !string.IsNullOrWhiteSpace(summary))),
            Artifacts = artifacts,
            DiffFilesChanged = report.Files,
            DiffInsertions = report.Insertions,
            DiffDeletions = report.Deletions,
        };
        _ = await stateStore.SaveDeliveryRecordAsync(
            projectStateId, project, checkout, task.Id, pending, cancellationToken).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, task.Id, "Delivery", message);
        return new TaskIntegrationOutcome(Completed: false, AwaitingOwner: true);
    }

    private async Task<TaskDeliveryArtifactSummary?> StageArtifactsBestEffortAsync(
        RepositoryIdentity project,
        string checkout,
        int taskId,
        ProjectSetupObservation? setup,
        string worktreePath,
        string? baseSha,
        string? candidateSha,
        CancellationToken cancellationToken)
    {
        if (artifactStore is null)
        {
            return null;
        }

        try
        {
            var tempArtifactsDir = Path.Combine(checkout, ".devagents", "deliveries", $"tmp-task-{taskId}");
            var retentionHours = workspace.ResolveEffectiveDeliveryArtifactRetentionHours(project);
            var staged = await artifactStore.StageAsync(
                checkout,
                taskId,
                setup?.Configuration.DeliveryArtifacts,
                worktreePath,
                Directory.Exists(tempArtifactsDir) ? tempArtifactsDir : null,
                baseSha,
                candidateSha,
                retentionHours,
                cancellationToken).ConfigureAwait(false);
            if (Directory.Exists(tempArtifactsDir))
            {
                try
                {
                    Directory.Delete(tempArtifactsDir, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Best-effort temp cleanup.
                }
            }

            return staged;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            return null;
        }
    }

    private static string ShortSha(string sha)
    {
        return sha.Length > 7 ? sha[..7] : sha;
    }

    private readonly record struct TargetBranchKey(RepositoryIdentity Project, string TargetBranch);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not clean up the worktree after delivery of Task &{TaskId}.")]
    private static partial void LogWorktreeCleanupFailed(ILogger logger, Exception exception, int taskId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to delete remote branch `{BranchName}` for Task &{TaskId}: {Message}")]
    private static partial void LogRemoteBranchDeleteSkipped(
        ILogger logger, Exception exception, int taskId, string branchName, string message);
}