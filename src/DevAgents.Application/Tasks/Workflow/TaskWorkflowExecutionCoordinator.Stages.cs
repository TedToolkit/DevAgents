// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowExecutionCoordinator.Stages.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Agents;
using DevAgents.Agents.Planning;
using DevAgents.Agents.Review;
using DevAgents.Application.Activity;
using DevAgents.Application.Agents;
using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Diagnostics;
using DevAgents.Application.Projects;

namespace DevAgents.Application.Tasks;

public sealed partial class TaskWorkflowExecutionCoordinator
{
    private async Task<(PreparedTask Task, TaskWorkflowRevision Workflow, bool Succeeded, string VerificationSummary)>
        ExecuteSlicesAndVerificationAsync(
            Guid workspaceId,
            Guid projectStateId,
            RepositoryIdentity project,
            string checkout,
            TaskWorktreeHandle worktree,
            PreparedTask task,
            TaskWorkflowRevision workflow,
            TaskWorkflowProfile profile,
            ProjectSetupObservation? setup,
            string contextMap,
            ResolvedOutputLanguage outputLanguage,
            string wipPatchPath,
            string? initialFailureDigest,
            AgentSessionArchiveScope sessionScope,
            CancellationToken cancellationToken)
    {
        var reworkRound = 0;
        var pendingFailureDigest = initialFailureDigest;
        var review = workflow.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Review);
        var latestReview = review is { Attempts.Count: > 0, } ? review.Attempts[^1] : null;
        var feedbackImages = latestReview is { Actor: TaskWorkflowActor.Human, State: TaskWorkflowAttemptState.ChangesRequested, }
            && task.Delivery?.ApprovalDefinitionRevision == task.Current.Revision
            ? task.Delivery.FeedbackImages
            : null;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var passedSummaries = new List<string>();
            foreach (var slice in workflow.Slices)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var sliceProfile = slice.Profile ?? profile;
                var wipSummary = await TaskWorkflowSliceExecutor.ReadWipSummaryIfExistsAsync(wipPatchPath, cancellationToken)
                    .ConfigureAwait(false);
                var targetFiles = _sliceTargetFiles.TryGetValue((projectStateId, task.Id, slice.Id), out var mappedFiles)
                    ? mappedFiles
                    : ExtractScopePaths(task.Current.Scope);

                // Review feedback reopens only the last slice. Passed TDD slices must not consume its guidance.
                var images = slice.Id == workflow.Slices[^1].Id ? feedbackImages : null;
                if (sliceProfile == TaskWorkflowProfile.CodeTdd)
                {
                    var (afterCodeWorkflow, codeOk, codeSummary) = await _sliceExecutor.ExecuteCodeTddSliceAsync(
                        workspaceId, projectStateId, project, checkout, worktree.WorktreePath, worktree.BaseCommitSha,
                        task, workflow, slice, targetFiles, setup, contextMap, outputLanguage,
                        passedSummaries, pendingFailureDigest, cancellationToken, images).ConfigureAwait(false);
                    workflow = afterCodeWorkflow;
                    if (slice.Id == workflow.Slices[^1].Id)
                    {
                        pendingFailureDigest = null;
                    }

                    if (!codeOk)
                    {
                        return (task, workflow, false, codeSummary);
                    }

                    passedSummaries.Add($"Slice #{slice.Id} ({slice.Title}): {codeSummary}");
                    continue;
                }

                var implStage = slice.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Implementation)
                    ?? (slice.Stages.Count > 0 ? slice.Stages[0] : null);
                if (implStage is null)
                {
                    continue;
                }

                if (TaskWorkflowStateStore.IsStagePassed(implStage))
                {
                    var passedSummary = implStage.Attempts.Count > 0
                        ? implStage.Attempts[^1].Summary ?? "Completed."
                        : "Completed.";
                    passedSummaries.Add($"Slice #{slice.Id} ({slice.Title}): {passedSummary}");
                    continue;
                }

                var resumeSliceSessionId = implStage.Attempts
                    .LastOrDefault(a => !string.IsNullOrWhiteSpace(a.SessionId))?.SessionId;
                var (updatedWorkflow, sliceSucceeded, sliceSummary) = sliceProfile == TaskWorkflowProfile.Investigation
                    ? await _sliceExecutor.ExecuteInvestigationSliceAsync(
                        workspaceId, projectStateId, project, checkout, worktree.WorktreePath, worktree.BaseCommitSha,
                        task, workflow, slice, implStage, contextMap, outputLanguage, pendingFailureDigest,
                        resumeSliceSessionId, cancellationToken, sessionScope, images).ConfigureAwait(false)
                    : await _sliceExecutor.ExecuteDocumentationSliceAsync(
                        workspaceId, projectStateId, project, checkout, worktree.WorktreePath, worktree.BaseCommitSha,
                        task, workflow, slice, implStage, targetFiles, contextMap, outputLanguage,
                        passedSummaries, pendingFailureDigest, wipSummary, wipPatchPath, sliceProfile,
                        resumeSliceSessionId, cancellationToken, sessionScope, images).ConfigureAwait(false);
                workflow = updatedWorkflow;
                pendingFailureDigest = null;

                if (!sliceSucceeded)
                {
                    return (task, workflow, false, sliceSummary);
                }

                passedSummaries.Add($"Slice #{slice.Id} ({slice.Title}): {sliceSummary}");
            }

            if (feedbackImages is not null)
            {
                task = await _stateStore.SaveDeliveryRecordAsync(projectStateId, project, checkout, task.Id,
                    task.Delivery! with { FeedbackImages = null, }, cancellationToken).ConfigureAwait(false);
                feedbackImages = null;
            }

            var verificationStage = workflow.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Verification);
            if (verificationStage is null)
            {
                return (task, workflow, true, "Verification skipped.");
            }

            var candidateSha = await _worktrees.ResolveHeadShaAsync(
                worktree.WorktreePath, worktree.BaseCommitSha, cancellationToken).ConfigureAwait(false);
            if (TaskWorkflowStateStore.IsStagePassed(verificationStage)
                && string.Equals(verificationStage.Attempts[^1].CandidateRevision, candidateSha, StringComparison.OrdinalIgnoreCase))
            {
                return (task, workflow, true, verificationStage.Attempts[^1].Summary ?? "Verification passed.");
            }

            var tempArtifactsDir = _artifactStore is not null
                ? Path.Combine(checkout, ".devagents", "deliveries", $"tmp-task-{task.Id}")
                : null;
            var verifyRequest = new TaskVerificationRequest(
                projectStateId,
                worktree.WorktreePath,
                worktree.BaseCommitSha,
                candidateSha,
                profile,
                ExtractScopePaths(task.Current.Scope),
                setup?.Configuration.VerificationScript,
                setup?.VerificationScriptBlobSha,
                RunScript: profile == TaskWorkflowProfile.CodeTdd
                    || (profile == TaskWorkflowProfile.Documentation
                        && setup?.VerificationScriptPresent == true
                        && !string.IsNullOrWhiteSpace(setup.Configuration.VerificationScript)),
                DeliveryArtifactsDirectory: tempArtifactsDir);

            var (afterVerifyWorkflow, verifyOutcome) = await ExecuteVerificationStageAsync(
                projectStateId, project, checkout, task.Id, workflow, verificationStage, verifyRequest, cancellationToken)
                .ConfigureAwait(false);
            workflow = afterVerifyWorkflow;

            if (verifyOutcome.Passed)
            {
                return (task, workflow, true, verifyOutcome.Summary);
            }

            reworkRound++;
            if (reworkRound > MAX_SLICE_REWORK_ROUNDS || workflow.Slices.Count == 0)
            {
                return (task, workflow, false, verifyOutcome.FailureDigest ?? verifyOutcome.Summary);
            }

            pendingFailureDigest = verifyOutcome.FailureDigest ?? verifyOutcome.Summary;
            workflow = await _stateStore.ReopenLastSliceForReworkAsync(
                projectStateId, project, checkout, task.Id, workflow, pendingFailureDigest, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task<(PreparedTask Task, TaskWorkflowRevision Workflow)> ExecutePlanningStageAsync(
        Guid workspaceId,
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        string worktreePath,
        string baseCommitSha,
        PreparedTask task,
        TaskWorkflowRevision workflow,
        TaskWorkflowStage planningStage,
        string contextMap,
        ResolvedOutputLanguage outputLanguage,
        string? priorReviewFindings,
        string? diffStat,
        CancellationToken cancellationToken)
    {
        var roleAssignment = _workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Planning)
            ?? _workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Prepare)
            ?? _workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Developer);
        workflow = await _stateStore.BeginAgentAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, planningStage,
            baseCommitSha, "Planning workflow slices.", roleAssignment, cancellationToken)
            .ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, task.Id, planningStage.Title, "Planning slices...");

        var prompt = TaskWorkflowPlanningPromptBuilder.Build(
            task.Current,
            contextMap,
            outputLanguage,
            workflow.Profile ?? TaskWorkflowProfileClassifier.InferDefault(task.Current),
            priorReviewFindings,
            diffStat);
        var schema = StrictJsonSchemaBuilder.Build(AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload);
        var permit = new DispatchPermit(
            workspaceId, projectStateId, project, task.Id, task.Current.Revision, task.Current.TargetBranch,
            worktreePath, AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode, readOnlyFrame: true,
            _time.GetUtcNow());

        var progress = CreateThrottledProgress(projectStateId, project, task.Id, planningStage.Title);

        var result = await _agents.ExecuteStageAsync(
            permit, prompt, progress, schema, null, roleAssignment, cancellationToken,
            diagnosticContext: new AgentDiagnosticContext(
                Source: "TaskWorkflow",
                ProjectStateId: projectStateId,
                ObjectKind: "Task",
                ObjectId: task.Id,
                Stage: planningStage.Title,
                Role: nameof(AgentRole.Planning))).ConfigureAwait(false);

        if (result.Status == AgentRunStatus.Canceled || cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (result.Status != AgentRunStatus.Completed || string.IsNullOrWhiteSpace(result.FinalResponse))
        {
            var reason = result.Diagnostic ?? $"Planning failed with status {result.Status}.";
            _ = await _stateStore.CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, planningStage.Id,
                TaskWorkflowAttemptState.Failed, reason,
                [new(TaskWorkflowEvidenceKind.Assessed, reason, result.RunId ?? result.SessionId, baseCommitSha),],
                result, baseCommitSha, cancellationToken).ConfigureAwait(false);
            RaiseWorkflowChanged(projectStateId, project, task.Id, planningStage.Title, reason);
            throw new InvalidOperationException(reason);
        }

        var plan = JsonSerializer.Deserialize(result.FinalResponse, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload)
            ?? throw new InvalidDataException("Planner returned an empty plan payload.");

        var resolvedProfile = TaskWorkflowProfileClassifier.TryParseProfile(plan.Profile, out var parsedProfile)
            ? parsedProfile
            : (workflow.Profile ?? TaskWorkflowProfile.Documentation);

        var knownCriteria = task.Current.AcceptanceCriteria.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var defaultCriteria = task.Current.AcceptanceCriteria.Select(item => item.Id).ToArray();
        var nextStageId = workflow.Stages.Concat(workflow.Slices.SelectMany(slice => slice.Stages))
            .Select(stage => stage.Id)
            .DefaultIfEmpty(0)
            .Max() + 1;
        var slices = new List<TaskImplementationSlice>();
        var rawSlices = plan.Slices is { Count: > 0, }
            ? plan.Slices
            : [new TaskWorkflowSlicePlanPayload(task.Current.Title, task.Current.Objective, defaultCriteria, plan.TargetFiles),];

        for (var i = 0; i < rawSlices.Count; i++)
        {
            var slicePlan = rawSlices[i];
            var sliceId = i + 1;
            var criterionIds = slicePlan.CriterionIds
                .Where(knownCriteria.Contains)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (criterionIds.Length == 0)
            {
                criterionIds = defaultCriteria;
            }

            var sliceProfile = TaskWorkflowProfileClassifier.TryParseProfile(slicePlan.Profile, out var parsedSliceProfile)
                ? parsedSliceProfile
                : resolvedProfile;
            var sliceStages = new List<TaskWorkflowStage>();
            if (sliceProfile == TaskWorkflowProfile.CodeTdd)
            {
                sliceStages.Add(new TaskWorkflowStage(nextStageId++, "Slice Red test", TaskWorkflowStageKind.Test, []));
                sliceStages.Add(new TaskWorkflowStage(nextStageId++, "Implement", TaskWorkflowStageKind.Implementation, []));
            }
            else if (sliceProfile == TaskWorkflowProfile.Investigation)
            {
                sliceStages.Add(new TaskWorkflowStage(nextStageId++, "Investigate", TaskWorkflowStageKind.Implementation, []));
            }
            else
            {
                sliceStages.Add(new TaskWorkflowStage(nextStageId++, "Author docs", TaskWorkflowStageKind.Implementation, []));
            }

            slices.Add(new TaskImplementationSlice(
                sliceId, slicePlan.Title, slicePlan.Objective, criterionIds, sliceStages, sliceProfile));
            if (slicePlan.TargetFiles is { Count: > 0, })
            {
                _sliceTargetFiles[(projectStateId, task.Id, sliceId)] = slicePlan.TargetFiles;
            }
            else if (plan.TargetFiles is { Count: > 0, })
            {
                _sliceTargetFiles[(projectStateId, task.Id, sliceId)] = plan.TargetFiles;
            }
        }

        var stagesAfterPlanning = new List<TaskWorkflowStage>();
        stagesAfterPlanning.Add(new(nextStageId++, "Verification", TaskWorkflowStageKind.Verification, []));
        if (resolvedProfile != TaskWorkflowProfile.Investigation)
        {
            stagesAfterPlanning.Add(new(nextStageId, "Review", TaskWorkflowStageKind.Review, []));
        }

        var planSummary = string.IsNullOrWhiteSpace(plan.Rationale)
            ? $"Planned {slices.Count} slice(s) under {resolvedProfile} profile."
            : plan.Rationale;

        var resolvedBranch = TaskWorkflowDeliveryExecutor.ResolveTaskBranchName(task, resolvedProfile, plan.BranchName);

        var claim = await _store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var currentTask = claim.Data.Tasks.Single(item => item.Id == task.Id);
        var targetRev = currentTask.WorkflowRevisions!.Single(rev => rev.Revision == workflow.Revision);
        var updatedPlanning = TaskWorkflowStateStore.FinishLastAttempt(
            targetRev.Stages.Single(s => s.Id == planningStage.Id),
            TaskWorkflowAttemptState.Passed,
            planSummary,
            [new(TaskWorkflowEvidenceKind.Assessed, planSummary, result.RunId ?? result.SessionId, baseCommitSha),],
            result,
            baseCommitSha,
            _time.GetUtcNow());

        var remainingStages = targetRev.Stages.Where(s =>
            s.Id != planningStage.Id
            && s.Kind is not (TaskWorkflowStageKind.Verification or TaskWorkflowStageKind.Review or TaskWorkflowStageKind.Delivery));
        var updatedRevision = targetRev with
        {
            Profile = resolvedProfile,
            Stages = [.. remainingStages, updatedPlanning, .. stagesAfterPlanning,],
            Slices = slices,
        };
        var updatedTask = TaskWorkflowStateStore.ReplaceWorkflowRevision(currentTask, updatedRevision) with
        {
            WorktreeBranch = resolvedBranch,
        };
        await TaskWorkflowStateStore.CommitTaskAsync(claim, updatedTask, cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, task.Id, planningStage.Title, planSummary);
        return (updatedTask, updatedRevision);
    }

    private async Task<(TaskWorkflowRevision Workflow, TaskVerificationOutcome Outcome)> ExecuteVerificationStageAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        TaskWorkflowRevision workflow,
        TaskWorkflowStage verificationStage,
        TaskVerificationRequest request,
        CancellationToken cancellationToken)
    {
        workflow = await _stateStore.BeginHarnessAttemptAsync(
            projectStateId, project, checkout, taskId, workflow.Revision, verificationStage,
            request.CandidateCommitSha, "Running deterministic verification.", cancellationToken)
            .ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, taskId, verificationStage.Title, "Verifying candidate...");

        var outcome = await _verifier.VerifyAsync(request, cancellationToken).ConfigureAwait(false);
        var state = outcome.Passed ? TaskWorkflowAttemptState.Passed : TaskWorkflowAttemptState.Failed;
        var summary = outcome.Passed ? outcome.Summary : (outcome.FailureDigest ?? outcome.Summary);
        workflow = await _stateStore.CompleteAttemptAsync(
            projectStateId, project, checkout, taskId, workflow.Revision, verificationStage.Id,
            state, summary,
            [new(TaskWorkflowEvidenceKind.Verified, outcome.Summary, outcome.ArtifactReference, request.CandidateCommitSha),],
            null, request.CandidateCommitSha, cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, taskId, verificationStage.Title, outcome.Summary);
        return (workflow, outcome);
    }

    private async Task<(TaskWorkflowRevision Workflow, ReviewOutcome Outcome, string? SessionId)> ExecuteReviewStageAsync(
        Guid workspaceId,
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        string worktreePath,
        string candidateSha,
        PreparedTask task,
        TaskWorkflowRevision workflow,
        TaskWorkflowStage reviewStage,
        TaskWorkflowProfile profile,
        string verificationSummary,
        string diffStat,
        string diffContent,
        ResolvedOutputLanguage outputLanguage,
        string? resumeSessionId,
        AgentSessionArchiveScope sessionScope,
        CancellationToken cancellationToken)
    {
        var roleAssignment = _workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Reviewer);
        workflow = await _stateStore.BeginAgentAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, reviewStage,
            candidateSha, "Running independent review.", roleAssignment, cancellationToken)
            .ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, task.Id, reviewStage.Title, "Reviewing candidate...");

        var contextMap = BuildContextMap(project, task.Current.TargetBranch, candidateSha, ProjectContextRole.Reviewer);
        var prompt = TaskReviewPromptBuilder.Build(
            task.Current, candidateSha, verificationSummary, diffStat, diffContent, contextMap, outputLanguage);
        var schema = StrictJsonSchemaBuilder.Build(AgentReviewJsonContext.Default.TaskReviewPayload);

        var effects = profile == TaskWorkflowProfile.Documentation
            ? AgentEffect.ReadRepositoryRevision
            : AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode;
        var permit = new DispatchPermit(
            workspaceId, projectStateId, project, task.Id, task.Current.Revision, task.Current.TargetBranch,
            worktreePath, effects, readOnlyFrame: true,
            _time.GetUtcNow());
        var result = await _agents.ExecuteStageAsync(
            permit, prompt, null, schema, null, roleAssignment, cancellationToken,
            resumeSessionId: resumeSessionId,
            archiveSessionAfterCompletion: false,
            diagnosticContext: new AgentDiagnosticContext(
                Source: "TaskWorkflow",
                ProjectStateId: projectStateId,
                ObjectKind: "Task",
                ObjectId: task.Id,
                Stage: reviewStage.Title,
                Role: nameof(AgentRole.Reviewer))).ConfigureAwait(false);
        sessionScope.Track(result, worktreePath);

        if (result.Status == AgentRunStatus.Canceled || cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (result.Status != AgentRunStatus.Completed || string.IsNullOrWhiteSpace(result.FinalResponse))
        {
            var reason = result.Diagnostic ?? $"Review ended with status {result.Status}.";
            workflow = await _stateStore.CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, reviewStage.Id,
                TaskWorkflowAttemptState.Failed, reason, [], result, candidateSha, cancellationToken).ConfigureAwait(false);
            return (workflow, new(ReviewRouteAction.Failed, reason), result.SessionId);
        }

        var payload = JsonSerializer.Deserialize(result.FinalResponse, AgentReviewJsonContext.Default.TaskReviewPayload)
            ?? throw new InvalidDataException("Reviewer returned an empty review payload.");

        var findingsText = payload.Findings is { Count: > 0, }
            ? string.Join('\n', payload.Findings.Select(f => $"- [{f.Severity}] `{f.FilePath}`: {f.Summary}"))
            : payload.Summary;

        var action = payload.Verdict.Trim().ToUpperInvariant() switch
        {
            "APPROVED" => ReviewRouteAction.Approved,
            "SLICEREWORK" => ReviewRouteAction.SliceRework,
            "REPLAN" => ReviewRouteAction.Replan,
            _ => ReviewRouteAction.Escalate,
        };

        var attemptState = action switch
        {
            ReviewRouteAction.Approved => TaskWorkflowAttemptState.Passed,
            ReviewRouteAction.Escalate => TaskWorkflowAttemptState.NeedsInput,
            ReviewRouteAction.SliceRework or ReviewRouteAction.Replan => TaskWorkflowAttemptState.ChangesRequested,
            _ => TaskWorkflowAttemptState.Failed,
        };

        workflow = await _stateStore.CompleteAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, reviewStage.Id,
            attemptState, payload.Summary,
            [new(TaskWorkflowEvidenceKind.Assessed, findingsText, result.RunId ?? result.SessionId, candidateSha),],
            result, candidateSha, cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, task.Id, reviewStage.Title, payload.Summary);
        return (workflow, new(action, findingsText), result.SessionId);
    }

    private async Task SettleNeedsInputAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        TaskWorkflowRevision workflow,
        TaskWorkflowStage stage,
        string reason,
        CancellationToken cancellationToken)
    {
        _ = await _stateStore.AppendAttemptAsync(
            projectStateId, project, checkout, taskId, workflow.Revision, stage.Id,
            new TaskWorkflowAttempt(
                stage.Attempts.Count + 1,
                TaskWorkflowAttemptState.NeedsInput,
                TaskWorkflowActor.Harness,
                _time.GetUtcNow(),
                _time.GetUtcNow(),
                null,
                reason,
                []),
            cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, taskId, stage.Title, reason);
    }

    private async Task SettleInterruptedAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string? checkout,
        int taskId,
        string? worktreePath,
        string? wipPatchPath)
    {
        if (!string.IsNullOrWhiteSpace(worktreePath) && !string.IsNullOrWhiteSpace(wipPatchPath))
        {
            try
            {
                _ = await _worktrees.ExportWipPatchAndResetAsync(worktreePath, wipPatchPath, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (_logger is not null)
                {
                    LogWipExportFailed(_logger, ex, taskId);
                }
            }
        }

        if (ResolveCheckoutForSettle(projectStateId, project, checkout) is not { } resolvedCheckout)
        {
            return;
        }

        await _stateStore.SettleRunningAttemptAsync(
            projectStateId, project, resolvedCheckout, taskId, TaskWorkflowAttemptState.Interrupted, "Paused by owner.")
            .ConfigureAwait(false);
    }

    private async Task SettleFailedAsync(
        Guid projectStateId, RepositoryIdentity project, string? checkout, int taskId, string reason)
    {
        if (ResolveCheckoutForSettle(projectStateId, project, checkout) is not { } resolvedCheckout)
        {
            return;
        }

        await _stateStore.SettleRunningAttemptAsync(
            projectStateId, project, resolvedCheckout, taskId, TaskWorkflowAttemptState.Failed, reason)
            .ConfigureAwait(false);
    }

    private async Task<bool> HandleIntegrationConflictBounceBackAsync(
        Guid workspaceId,
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        TaskWorktreeHandle worktree,
        PreparedTask task,
        TaskWorkflowRevision workflow,
        TaskWorkflowProfile profile,
        ProjectSetupObservation? setup,
        string contextMap,
        ResolvedOutputLanguage outputLanguage,
        TaskIntegrationOutcome integration,
        int reworkRound,
        AgentSessionArchiveScope sessionScope,
        string? ownerGuidance,
        CancellationToken cancellationToken)
    {
        var oldBaseSha = integration.OldBaseSha ?? worktree.BaseCommitSha;
        var candidateSha = integration.CandidateSha ?? worktree.BaseCommitSha;
        var targetSha = integration.NewTargetSha ?? worktree.BaseCommitSha;
        var isPureCiFailure = integration.ConflictKind == IntegrationConflictKind.RemoteChecksFailed
            && string.Equals(oldBaseSha, targetSha, StringComparison.OrdinalIgnoreCase);

        var conflictWorkspace = isPureCiFailure
            ? new TaskConflictWorkspaceResult(targetSha, null, null, null, [])
            : await _worktrees.PrepareConflictResolutionWorktreeAsync(
                worktree.WorktreePath, oldBaseSha, candidateSha, targetSha, cancellationToken).ConfigureAwait(false);

        var devRole = _workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Developer);
        var reviewRole = _workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Reviewer);
        var scopePaths = ExtractScopePaths(task.Current.Scope);

        var lastSlice = workflow.Slices.Count > 0 ? workflow.Slices[^1] : null;
        var implStage = lastSlice?.Stages.FirstOrDefault(s => s.Kind == TaskWorkflowStageKind.Implementation)
            ?? (lastSlice is { Stages.Count: > 0, } ? lastSlice.Stages[^1] : null)
            ?? workflow.Stages[^1];
        var verificationStage = workflow.Stages.FirstOrDefault(s => s.Kind == TaskWorkflowStageKind.Verification);
        var reviewStage = workflow.Stages.FirstOrDefault(s => s.Kind == TaskWorkflowStageKind.Review) ?? implStage;

        string? reviewFindings = null;
        for (var attempt = 0; attempt <= MAX_SLICE_REWORK_ROUNDS; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            workflow = await _stateStore.BeginAgentAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, implStage,
                targetSha, $"Resolving integration conflict on `{task.Current.TargetBranch}`.", devRole, cancellationToken)
                .ConfigureAwait(false);
            implStage = workflow.Slices.SelectMany(s => s.Stages).Concat(workflow.Stages)
                .Single(s => s.Id == implStage.Id);
            RaiseWorkflowChanged(
                projectStateId, project, task.Id, implStage.Title,
                $"Resolving conflict onto `{task.Current.TargetBranch}`...");

            var devPrompt = isPureCiFailure
                ? IntegrationConflictPromptBuilder.BuildCiFailureFix(
                    task.Current,
                    task.Current.TargetBranch,
                    targetSha,
                    integration.FailureDigest,
                    contextMap,
                    outputLanguage,
                    ownerGuidance,
                    reviewFindings)
                : IntegrationConflictPromptBuilder.BuildDeveloper(
                    task.Current,
                    task.Current.TargetBranch,
                    targetSha,
                    conflictWorkspace.ConflictingFiles,
                    integration.FailureDigest,
                    conflictWorkspace.UpstreamSummary,
                    conflictWorkspace.UpstreamDiff,
                    conflictWorkspace.CandidateDiff,
                    contextMap,
                    outputLanguage,
                    reviewFindings,
                    ownerGuidance);
            var devSchema = StrictJsonSchemaBuilder.Build(
                AgentPlanningJsonContext.Default.IntegrationConflictResolutionPayload);
            var devPermit = new DispatchPermit(
                workspaceId, projectStateId, project, task.Id, task.Current.Revision, task.Current.TargetBranch,
                worktree.WorktreePath,
                AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode
                    | AgentEffect.WriteWorktreeCode | AgentEffect.WriteWorktreeTests,
                readOnlyFrame: false,
                _time.GetUtcNow());

            var devResult = await _agents.ExecuteStageAsync(
                devPermit, devPrompt, CreateThrottledProgress(projectStateId, project, task.Id, implStage.Title),
                devSchema, null, devRole, cancellationToken).ConfigureAwait(false);
            if (devResult.Status == AgentRunStatus.Canceled || cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            if (devResult.Status != AgentRunStatus.Completed || string.IsNullOrWhiteSpace(devResult.FinalResponse))
            {
                var err = devResult.Diagnostic ?? $"Conflict resolution ended with status {devResult.Status}.";
                _ = await _stateStore.CompleteAttemptAsync(
                    projectStateId, project, checkout, task.Id, workflow.Revision, implStage.Id,
                    TaskWorkflowAttemptState.Failed, err, [], devResult, targetSha, cancellationToken)
                    .ConfigureAwait(false);
                return false;
            }

            var devPayload = JsonSerializer.Deserialize(
                devResult.FinalResponse, AgentPlanningJsonContext.Default.IntegrationConflictResolutionPayload)
                ?? throw new InvalidDataException("Developer returned an empty conflict resolution payload.");

            if (string.Equals(devPayload.Outcome, "FunctionalConflict", StringComparison.OrdinalIgnoreCase))
            {
                var reason = devPayload.ConflictExplanation ?? devPayload.Summary;
                _ = await _stateStore.CompleteAttemptAsync(
                    projectStateId, project, checkout, task.Id, workflow.Revision, implStage.Id,
                    TaskWorkflowAttemptState.NeedsInput, reason,
                    [new(TaskWorkflowEvidenceKind.Assessed, reason, devResult.RunId ?? devResult.SessionId, targetSha),],
                    devResult, targetSha, cancellationToken).ConfigureAwait(false);
                await SaveEscalatedDeliveryRecordAsync(
                    projectStateId, project, checkout, task, targetSha, reworkRound, reason, cancellationToken)
                    .ConfigureAwait(false);
                await PublishActivityAsync(
                    projectStateId, project, task, AgentActivityRole.Implementer,
                    AgentActivityEventKind.TaskRecoveryNeedsAttention, AgentActivityAttention.ActionRequired,
                    reason, cancellationToken).ConfigureAwait(false);
                RaiseWorkflowChanged(projectStateId, project, task.Id, implStage.Title, reason);
                return false;
            }

            var commitMessage = string.IsNullOrWhiteSpace(devPayload.CommitMessage)
                ? $"merge(task-&{task.Id}): resolve conflict with {task.Current.TargetBranch}"
                : devPayload.CommitMessage.Trim();
            var commit = await _worktrees.CommitCheckpointAsync(
                worktree.WorktreePath, commitMessage, null, profile == TaskWorkflowProfile.Documentation,
                cancellationToken).ConfigureAwait(false);
            if (commit.FrameViolation is not null)
            {
                reviewFindings = commit.FrameViolation;
                _ = await _stateStore.CompleteAttemptAsync(
                    projectStateId, project, checkout, task.Id, workflow.Revision, implStage.Id,
                    TaskWorkflowAttemptState.ChangesRequested, commit.FrameViolation, [], devResult, targetSha, cancellationToken)
                    .ConfigureAwait(false);
                continue;
            }

            var resolvedSha = string.IsNullOrWhiteSpace(commit.CommitSha)
                ? await _worktrees.ResolveHeadShaAsync(worktree.WorktreePath, targetSha, cancellationToken).ConfigureAwait(false)
                : commit.CommitSha;
            _ = await _stateStore.CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, implStage.Id,
                TaskWorkflowAttemptState.Passed,
                $"Conflict resolved: {devPayload.Summary}",
                [new(TaskWorkflowEvidenceKind.Assessed, devPayload.Summary, resolvedSha, resolvedSha),],
                devResult, resolvedSha, cancellationToken).ConfigureAwait(false);

            var tempArtifactsDir = _artifactStore is not null
                ? Path.Combine(checkout, ".devagents", "deliveries", $"tmp-task-{task.Id}")
                : null;
            var verifyRequest = new TaskVerificationRequest(
                projectStateId,
                worktree.WorktreePath,
                targetSha,
                resolvedSha,
                profile,
                scopePaths,
                setup?.Configuration.VerificationScript,
                setup?.VerificationScriptBlobSha,
                RunScript: profile == TaskWorkflowProfile.CodeTdd
                    || (profile == TaskWorkflowProfile.Documentation
                        && setup?.VerificationScriptPresent == true
                        && !string.IsNullOrWhiteSpace(setup.Configuration.VerificationScript)),
                DeliveryArtifactsDirectory: tempArtifactsDir);

            TaskVerificationOutcome verifyOutcome;
            if (verificationStage is not null)
            {
                (workflow, verifyOutcome) = await ExecuteVerificationStageAsync(
                    projectStateId, project, checkout, task.Id, workflow, verificationStage, verifyRequest, cancellationToken)
                    .ConfigureAwait(false);
                verificationStage = workflow.Stages.FirstOrDefault(s => s.Id == verificationStage.Id);
            }
            else
            {
                verifyOutcome = await _verifier.VerifyAsync(verifyRequest, cancellationToken).ConfigureAwait(false);
            }

            if (!verifyOutcome.Passed)
            {
                reviewFindings = verifyOutcome.FailureDigest ?? verifyOutcome.Summary;
                continue;
            }

            if (isPureCiFailure)
            {
                if (task.Delivery is { } ciDelivery)
                {
                    _ = await _stateStore.SaveDeliveryRecordAsync(
                        projectStateId, project, checkout, task.Id,
                        ciDelivery with
                        {
                            BaseCommitSha = targetSha,
                            LastCommitSha = resolvedSha,
                            DeliveryPhase = TaskDeliveryPhases.IN_PROGRESS,
                            ApprovalRequestId = null,
                            ApprovedCommitSha = null,
                            Artifacts = null,
                            IntegrationReworkCount = reworkRound,
                            UpdatedAt = _time.GetUtcNow(),
                        },
                        cancellationToken).ConfigureAwait(false);
                }

                return true;
            }

            var diffStat = await _worktrees.GetDiffStatAsync(worktree.WorktreePath, targetSha, cancellationToken)
                .ConfigureAwait(false);
            var diffContent = await _worktrees.GetDiffAsync(
                worktree.WorktreePath, targetSha, MAX_REVIEW_DIFF_CHARS, cancellationToken).ConfigureAwait(false);
            var reviewContextMap = BuildContextMap(
                project, task.Current.TargetBranch, resolvedSha, ProjectContextRole.Reviewer);
            var reviewPrompt = TaskReviewPromptBuilder.BuildConflictPreservation(
                task.Current,
                resolvedSha,
                verifyOutcome.Summary,
                conflictWorkspace.UpstreamSummary,
                conflictWorkspace.UpstreamDiff,
                diffStat,
                diffContent,
                reviewContextMap,
                outputLanguage);
            var reviewSchema = StrictJsonSchemaBuilder.Build(AgentReviewJsonContext.Default.TaskReviewPayload);
            var reviewPermit = new DispatchPermit(
                workspaceId, projectStateId, project, task.Id, task.Current.Revision, task.Current.TargetBranch,
                worktree.WorktreePath,
                profile == TaskWorkflowProfile.Documentation
                    ? AgentEffect.ReadRepositoryRevision
                    : AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode,
                readOnlyFrame: true,
                _time.GetUtcNow());

            workflow = await _stateStore.BeginAgentAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, reviewStage,
                resolvedSha, "Auditing dual-preservation conflict resolution.", reviewRole, cancellationToken)
                .ConfigureAwait(false);
            reviewStage = workflow.Stages.Concat(workflow.Slices.SelectMany(s => s.Stages))
                .Single(s => s.Id == reviewStage.Id);
            RaiseWorkflowChanged(
                projectStateId, project, task.Id, reviewStage.Title,
                "Reviewing conflict resolution...");

            var reviewResult = await _agents.ExecuteStageAsync(
                reviewPermit, reviewPrompt, null, reviewSchema, null, reviewRole, cancellationToken)
                .ConfigureAwait(false);
            if (reviewResult.Status == AgentRunStatus.Canceled || cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            if (reviewResult.Status != AgentRunStatus.Completed || string.IsNullOrWhiteSpace(reviewResult.FinalResponse))
            {
                var err = reviewResult.Diagnostic ?? $"Conflict review ended with status {reviewResult.Status}.";
                _ = await _stateStore.CompleteAttemptAsync(
                    projectStateId, project, checkout, task.Id, workflow.Revision, reviewStage.Id,
                    TaskWorkflowAttemptState.Failed, err, [], reviewResult, resolvedSha, cancellationToken)
                    .ConfigureAwait(false);
                return false;
            }

            sessionScope.Track(reviewResult, worktree.WorktreePath);

            var reviewPayload = JsonSerializer.Deserialize(
                reviewResult.FinalResponse, AgentReviewJsonContext.Default.TaskReviewPayload)
                ?? throw new InvalidDataException("Reviewer returned an empty conflict review payload.");
            var verdict = reviewPayload.Verdict.Trim().ToUpperInvariant();
            if (verdict == "APPROVED")
            {
                var evidence = new TaskWorkflowEvidence(
                    TaskWorkflowEvidenceKind.Assessed,
                    reviewPayload.Summary,
                    reviewResult.RunId ?? reviewResult.SessionId,
                    resolvedSha);
                _ = await _stateStore.CompleteAttemptAsync(
                    projectStateId, project, checkout, task.Id, workflow.Revision, reviewStage.Id,
                    TaskWorkflowAttemptState.Passed,
                    $"Dual-preservation review approved: {reviewPayload.Summary}",
                    [evidence,],
                    reviewResult, resolvedSha, cancellationToken).ConfigureAwait(false);

                if (task.Delivery is { } existingDelivery)
                {
                    _ = await _stateStore.SaveDeliveryRecordAsync(
                        projectStateId, project, checkout, task.Id,
                        existingDelivery with
                        {
                            BaseCommitSha = targetSha,
                            LastCommitSha = resolvedSha,
                            DeliveryPhase = TaskDeliveryPhases.IN_PROGRESS,
                            ApprovalRequestId = null,
                            ApprovedCommitSha = null,
                            Artifacts = null,
                            IntegrationReworkCount = reworkRound,
                            UpdatedAt = _time.GetUtcNow(),
                        },
                        cancellationToken).ConfigureAwait(false);
                }

                return true;
            }

            var findingsText = reviewPayload.Findings is { Count: > 0, }
                ? string.Join('\n', reviewPayload.Findings.Select(f => $"- [{f.Severity}] `{f.FilePath}`: {f.Summary}"))
                : reviewPayload.Summary;

            if (verdict == "SLICEREWORK")
            {
                reviewFindings = findingsText;
                _ = await _stateStore.CompleteAttemptAsync(
                    projectStateId, project, checkout, task.Id, workflow.Revision, reviewStage.Id,
                    TaskWorkflowAttemptState.ChangesRequested, reviewPayload.Summary,
                    [new(TaskWorkflowEvidenceKind.Assessed, findingsText, reviewResult.RunId ?? reviewResult.SessionId, resolvedSha),],
                    reviewResult, resolvedSha, cancellationToken).ConfigureAwait(false);
                continue;
            }

            _ = await _stateStore.CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, reviewStage.Id,
                TaskWorkflowAttemptState.NeedsInput, findingsText,
                [new(TaskWorkflowEvidenceKind.Assessed, findingsText, reviewResult.RunId ?? reviewResult.SessionId, resolvedSha),],
                reviewResult, resolvedSha, cancellationToken).ConfigureAwait(false);
            await SaveEscalatedDeliveryRecordAsync(
                projectStateId, project, checkout, task, targetSha, reworkRound, findingsText, cancellationToken)
                .ConfigureAwait(false);
            await PublishActivityAsync(
                projectStateId, project, task, AgentActivityRole.Reviewer,
                AgentActivityEventKind.TaskRecoveryNeedsAttention, AgentActivityAttention.ActionRequired,
                findingsText, cancellationToken).ConfigureAwait(false);
            RaiseWorkflowChanged(projectStateId, project, task.Id, reviewStage.Title, findingsText);
            return false;
        }

        var exhaustedMsg = reviewFindings ?? "Conflict resolution rework budget exhausted. Owner judgment required.";
        await SettleNeedsInputAsync(
            projectStateId, project, checkout, task.Id, workflow, reviewStage,
            exhaustedMsg,
            cancellationToken).ConfigureAwait(false);
        await SaveEscalatedDeliveryRecordAsync(
            projectStateId, project, checkout, task, targetSha, reworkRound, exhaustedMsg, cancellationToken)
            .ConfigureAwait(false);
        return false;
    }

    private async Task SaveEscalatedDeliveryRecordAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        PreparedTask task,
        string targetSha,
        int reworkRound,
        string statusMessage,
        CancellationToken cancellationToken)
    {
        if (task.Delivery is not { } existing)
        {
            return;
        }

        _ = await _stateStore.SaveDeliveryRecordAsync(
            projectStateId, project, checkout, task.Id,
            existing with
            {
                BaseCommitSha = targetSha,
                DeliveryPhase = TaskDeliveryPhases.FUNCTIONAL_CONFLICT_ESCALATED,
                IntegrationReworkCount = reworkRound,
                StatusMessage = statusMessage,
                UpdatedAt = _time.GetUtcNow(),
            },
            cancellationToken).ConfigureAwait(false);
    }

    private enum ReviewRouteAction
    {
        Approved = 0,

        SliceRework = 1,

        Replan = 2,

        Escalate = 3,

        Failed = 4,
    }

    private sealed record ReviewOutcome(ReviewRouteAction Action, string FindingsSummary);
}