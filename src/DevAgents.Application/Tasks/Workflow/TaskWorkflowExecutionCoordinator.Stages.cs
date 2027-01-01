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
using DevAgents.Application.Runtimes;

namespace DevAgents.Application.Tasks;

public sealed partial class TaskWorkflowExecutionCoordinator
{
    private static AgentSessionRef? LastDeveloperSession(TaskWorkflowRevision workflow, string worktreePath)
    {
        if (workflow.Slices.Count == 0)
        {
            return null;
        }

        var implementation = workflow.Slices[^1].Stages
            .FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Implementation);
        var attempt = implementation?.Attempts.LastOrDefault(item => item.Actor == TaskWorkflowActor.Agent
            && item.State == TaskWorkflowAttemptState.Passed);
        return AgentSessionRef.TryCreate(attempt?.Runtime, attempt?.SessionId, worktreePath, attempt?.SessionProfileDirectory);
    }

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
                var targetFiles = ResolveTargetFiles(task.Current.Scope, slice.TargetFiles ?? []);

                // Review feedback reopens only the last slice. Passed TDD slices must not consume its guidance.
                var images = slice.Id == workflow.Slices[^1].Id ? feedbackImages : null;
                var ownerRework = slice.Id == workflow.Slices[^1].Id && task.DeliveryApprovalRequired == true
                    && task.Delivery?.ApprovalDefinitionRevision == task.Current.Revision
                    && task.Delivery.WorktreePath == worktree.WorktreePath
                    && latestReview is { Actor: TaskWorkflowActor.Human, State: TaskWorkflowAttemptState.ChangesRequested, };
                var developer = ownerRework ? LastDeveloperSession(workflow, worktree.WorktreePath) : null;
                if (developer is { } prior && await _agents.IsSessionArchivedAsync(
                    prior.Runtime, prior.SessionId, prior.WorkingDirectory, prior.ProfileDirectory, cancellationToken)
                    .ConfigureAwait(false))
                {
                    developer = null;
                }

                if (sliceProfile == TaskWorkflowProfile.CodeTdd)
                {
                    var (afterCodeWorkflow, codeOk, codeSummary) = await _sliceExecutor.ExecuteCodeTddSliceAsync(
                        workspaceId, projectStateId, project, checkout, worktree,
                        task, workflow, slice, targetFiles, setup, contextMap, outputLanguage,
                        passedSummaries, pendingFailureDigest, sessionScope, ownerRework, developer, cancellationToken, images)
                        .ConfigureAwait(false);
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
                        passedSummaries, pendingFailureDigest, sliceProfile,
                        ownerRework ? null : resumeSliceSessionId, cancellationToken, sessionScope, images, developer)
                        .ConfigureAwait(false);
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

            var tempArtifactsDir = _artifactStore?.PrepareVerificationDirectory(checkout, task.Id);
            var verifyRequest = new TaskVerificationRequest(
                projectStateId,
                worktree.WorktreePath,
                worktree.BaseCommitSha,
                candidateSha,
                profile,
                WorkflowPaths(task, workflow),
                setup?.VerificationScriptPath,
                setup?.VerificationScriptBlobSha,
                RunScript: profile == TaskWorkflowProfile.CodeTdd
                    || (profile == TaskWorkflowProfile.Documentation
                        && setup?.VerificationScriptPresent == true
                        && !string.IsNullOrWhiteSpace(setup.VerificationScriptPath)),
                DeliveryArtifactsDirectory: tempArtifactsDir);

            var (afterVerifyWorkflow, verifyOutcome) = await _verification.ExecuteAsync(
                projectStateId, project, checkout, task.Id, workflow, verifyRequest, cancellationToken)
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

    private static string? ValidateReview(TaskReviewPayload review)
    {
        return string.IsNullOrWhiteSpace(review.Verdict) || review.Findings?.Any(item => item is null) == true
            ? "Provide $.verdict and use an array of objects for $.findings." : null;
    }

    private static string? ValidatePlan(TaskWorkflowPlanPayload plan)
    {
        if (!string.IsNullOrWhiteSpace(plan.OwnerQuestion))
        {
            return null;
        }

        if (!TaskWorkflowProfileClassifier.TryParseProfile(plan.Profile, out var profile) || !Enum.IsDefined(profile))
        {
            return "Set $.profile to CodeTdd, Documentation or Investigation.";
        }

        return plan.Slices?.Any(slice => slice?.CriterionIds is null
            || string.IsNullOrWhiteSpace(slice.Title) || string.IsNullOrWhiteSpace(slice.Objective)) != false
            ? "Provide $.slices as an array with a title, objective and criterionIds array for each slice." : null;
    }

    private async Task<(PreparedTask Task, TaskWorkflowRevision Workflow)?> ExecutePlanningStageAsync(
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
        var planningStageAttempt = await _stateStore.BeginAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow, planningStage,
            TaskWorkflowActor.Agent, baseCommitSha, "Planning workflow slices.", roleAssignment, cancellationToken)
            .ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, task.Id, planningStage.Title, "Planning slices...");

        var prompt = TaskWorkflowPlanningPromptBuilder.Build(
            task.Current.Sources.Count == 0 ? task.Current : task.Current with { PlanningRevision = baseCommitSha, },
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

        var diagnostic = new AgentDiagnosticContext(Source: "TaskWorkflow", ProjectStateId: projectStateId,
            ObjectKind: "Task", ObjectId: task.Id, Stage: planningStage.Title, Role: nameof(AgentRole.Planning));
        var planningCalls = 0;
        var (result, plan) = await ReadOnlyAgentReply.RequestAsync(
            prompt, schema, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload,
            async request =>
            {
                await _stateStore.RequireRunningAsync(planningStageAttempt, checkout, cancellationToken).ConfigureAwait(false);
                if (planningCalls++ > 0)
                {
                    RaiseWorkflowChanged(projectStateId, project, task.Id, planningStage.Title,
                        $"Correcting the plan format (retry {planningCalls - 1})...");
                }

                try
                {
                    return await _agents.ExecuteStageAsync(permit, request, progress, schema, null, roleAssignment, cancellationToken,
                        diagnosticContext: diagnostic).ConfigureAwait(false);
                }
                catch (InvalidOperationException error) when (RuntimeDispatchPolicy.IsSelectionError(error.Message))
                {
                    var (runtime, model, effort) = _agents.PreviewExecutor(roleAssignment);
                    return new(runtime ?? RuntimeKind.Codex, model, effort, null, null,
                        AgentRunStatus.Failed, false, null, [], error.Message);
                }
            }, ValidatePlan, cancellationToken).ConfigureAwait(false);

        if (result.Status == AgentRunStatus.Canceled)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (plan is null || !string.IsNullOrWhiteSpace(plan.OwnerQuestion))
        {
            var reason = plan?.OwnerQuestion?.Trim() ?? result.Diagnostic ?? $"Planning returned no complete plan ({result.Status}).";
            var selectionError = RuntimeDispatchPolicy.IsSelectionError(result.Diagnostic);
            var recoverable = !result.IsPartial && (result.InvalidStructuredOutput || selectionError);
            if (recoverable)
            {
                reason = selectionError
                    ? $"{result.Diagnostic} Check the Planner in Settings, then retry."
                    : $"The Planner could not format the plan after {planningCalls} attempts. Retry Planning when ready.";
            }

            var state = plan is not null || recoverable ? TaskWorkflowAttemptState.NeedsInput : TaskWorkflowAttemptState.Failed;
            _ = await _stateStore.CompleteAndAdvanceAsync(planningStageAttempt, checkout, state, reason,
                [new(TaskWorkflowEvidenceKind.Assessed, recoverable ? result.Diagnostic ?? reason : reason,
                    result.RunId ?? result.SessionId, baseCommitSha, RequiresExplicitRetry: recoverable),],
                result, baseCommitSha, cancellationToken).ConfigureAwait(false);
            await PublishActivityAsync(projectStateId, project, task, AgentActivityRole.Planner,
                AgentActivityEventKind.TaskRecoveryNeedsAttention, AgentActivityAttention.ActionRequired,
                reason, cancellationToken).ConfigureAwait(false);
            return null;
        }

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
                sliceStages.Add(new TaskWorkflowStage(nextStageId++, "Test implementation", TaskWorkflowStageKind.Verification, []));
                sliceStages.Add(new TaskWorkflowStage(nextStageId++, "Refactor", TaskWorkflowStageKind.Refactoring, []));
                sliceStages.Add(new TaskWorkflowStage(nextStageId++, "Test refactoring", TaskWorkflowStageKind.Verification, []));
            }
            else if (sliceProfile == TaskWorkflowProfile.Investigation)
            {
                sliceStages.Add(new TaskWorkflowStage(nextStageId++, "Investigate", TaskWorkflowStageKind.Implementation, []));
            }
            else
            {
                sliceStages.Add(new TaskWorkflowStage(nextStageId++, "Author docs", TaskWorkflowStageKind.Implementation, []));
            }

            var files = slicePlan.TargetFiles is { Count: > 0, } ? slicePlan.TargetFiles : plan.TargetFiles;
            slices.Add(new TaskImplementationSlice(
                sliceId, slicePlan.Title, slicePlan.Objective, criterionIds, sliceStages, sliceProfile,
                files is { Count: > 0, } ? files : null));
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

        var updatedTask = await _stateStore.CompleteAttemptAsync(
            planningStageAttempt, checkout, TaskWorkflowAttemptState.Passed, planSummary,
            [new(TaskWorkflowEvidenceKind.Assessed, planSummary, result.RunId ?? result.SessionId, baseCommitSha),],
            result, baseCommitSha, cancellationToken,
            revision => revision with
            {
                Profile = resolvedProfile,
                Stages =
                [
                    .. revision.Stages.Where(s => s.Kind is not (TaskWorkflowStageKind.Verification
                        or TaskWorkflowStageKind.Review or TaskWorkflowStageKind.Delivery)),
                    .. stagesAfterPlanning,
                ],
                Slices = slices,
            },
            resolvedBranch).ConfigureAwait(false) ?? throw planningStageAttempt.Rejected("Plan already processed");

        return (updatedTask, updatedTask.WorkflowRevisions![^1]);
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
        var reviewStageAttempt = await _stateStore.BeginAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow, reviewStage,
            TaskWorkflowActor.Agent, candidateSha, "Running independent review.", roleAssignment, cancellationToken)
            .ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, task.Id, reviewStage.Title, "Reviewing candidate...");

        var contextMap = BuildContextMap(project, task.Current.TargetBranch, candidateSha, ProjectContextRole.Reviewer);
        contextMap += await SourceContextAsync(projectStateId, project, checkout, task, cancellationToken).ConfigureAwait(false);
        var prompt = TaskReviewPromptBuilder.Build(
            task.Current, candidateSha, verificationSummary, diffStat, diffContent, contextMap, outputLanguage,
            workflow.LatestOwnerFeedback);
        var schema = StrictJsonSchemaBuilder.Build(AgentReviewJsonContext.Default.TaskReviewPayload);

        var effects = profile == TaskWorkflowProfile.Documentation
            ? AgentEffect.ReadRepositoryRevision
            : AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode;
        var permit = new DispatchPermit(
            workspaceId, projectStateId, project, task.Id, task.Current.Revision, task.Current.TargetBranch,
            worktreePath, effects, readOnlyFrame: true,
            _time.GetUtcNow());
        var diagnostic = new AgentDiagnosticContext(Source: "TaskWorkflow", ProjectStateId: projectStateId,
            ObjectKind: "Task", ObjectId: task.Id, Stage: reviewStage.Title, Role: nameof(AgentRole.Reviewer));
        var (result, payload) = await ReadOnlyAgentReply.RequestAsync(prompt, schema, AgentReviewJsonContext.Default.TaskReviewPayload,
            async request =>
            {
                await _stateStore.RequireRunningAsync(reviewStageAttempt, checkout, cancellationToken).ConfigureAwait(false);
                var run = await _agents.ExecuteStageAsync(permit, request, null, schema, null, roleAssignment, cancellationToken,
                    resumeSessionId: resumeSessionId, archiveSessionAfterCompletion: false, diagnosticContext: diagnostic)
                    .ConfigureAwait(false);
                sessionScope.Track(run, worktreePath);
                return run;
            }, ValidateReview, cancellationToken).ConfigureAwait(false);

        if (result.Status == AgentRunStatus.Canceled || cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (payload is null)
        {
            var reason = result.Diagnostic ?? $"Review ended with status {result.Status}.";
            workflow = await _stateStore.CompleteAndAdvanceAsync(
                reviewStageAttempt, checkout,
                TaskWorkflowAttemptState.Failed, reason, [], result, candidateSha, cancellationToken).ConfigureAwait(false);
            return (workflow, new(ReviewRouteAction.Failed, reason), result.SessionId);
        }

        var findingsText = ReviewPayloadFormatter.FormatFindingsMarkdown(payload);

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

        workflow = await _stateStore.CompleteAndAdvanceAsync(
            reviewStageAttempt, checkout,
            attemptState, payload.Summary,
            [new(TaskWorkflowEvidenceKind.Assessed, findingsText, result.RunId ?? result.SessionId, candidateSha),],
            result, candidateSha, cancellationToken).ConfigureAwait(false);
        return (workflow, new(action, findingsText), result.SessionId);
    }

    private async Task<string?> SettleInterruptedAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string? checkout,
        int taskId,
        TaskWorktreeHandle? worktree,
        WorkflowAttemptHandle? attempt)
    {
        var summary = "Paused by owner.";
        if (worktree is not null)
        {
            // Cancellation does not prove that every child writer has exited. Never reset or clean on pause.
            summary += $" Worktree and index left in place at {worktree.WorktreePath}. Confirm writers have stopped before resuming.";
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var snapshot = await _worktrees.InspectWipAsync(worktree, timeout.Token)
                    .ConfigureAwait(false);
                summary += snapshot.HasConflicts
                    ? " Resolve unmerged entries before resuming."
                    : $" Git status reported {snapshot.StatusEntryCount} entries.";
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                summary += " Git status failed. Inspect the original worktree and index manually before resuming.";
                if (_logger is not null)
                {
                    LogWipInspectionFailed(_logger, ex, taskId);
                }
            }
        }

        if (attempt is null || ResolveCheckoutForSettle(projectStateId, project, checkout) is not { } resolvedCheckout)
        {
            return null;
        }

        try
        {
            await SettleAttemptAsync(attempt, resolvedCheckout, TaskWorkflowAttemptState.Interrupted, summary)
                .ConfigureAwait(false);
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var error = $"Could not save the interruption. Check task storage and reconcile the task. {summary}";
            LastError = error;
            if (_logger is not null)
            {
                LogWorkflowExecutionFailed(_logger, ex, taskId, error);
            }

            RaiseWorkflowChanged(projectStateId, project, taskId, "Pause", error);
            return error;
        }
    }

    private async Task SettleAttemptAsync(
        WorkflowAttemptHandle attempt, string checkout, TaskWorkflowAttemptState state, string summary)
    {
        try
        {
            _ = await _stateStore.CompleteAttemptAsync(attempt, checkout, state, summary, [], null, null, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (WorkflowAttemptException ex) when (ex.OwnerCancelled && state == TaskWorkflowAttemptState.Failed)
        {
            await SettleAttemptAsync(attempt, checkout, TaskWorkflowAttemptState.Interrupted, ex.Message).ConfigureAwait(false);
        }
        catch (WorkflowAttemptException ex)
        {
            LastError = ex.Message;
            if (_logger is not null)
            {
                LogWorkflowExecutionFailed(_logger, ex, attempt.TaskId, ex.Message);
            }
        }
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
        var scopePaths = WorkflowPaths(task, workflow);

        var lastSlice = workflow.Slices.Count > 0 ? workflow.Slices[^1] : null;
        var implStage = lastSlice?.Stages.FirstOrDefault(s => s.Kind == TaskWorkflowStageKind.Implementation)
            ?? (lastSlice is { Stages.Count: > 0, } ? lastSlice.Stages[^1] : null)
            ?? workflow.Stages[^1];
        var reviewStage = workflow.Stages.FirstOrDefault(s => s.Kind == TaskWorkflowStageKind.Review) ?? implStage;

        string? reviewFindings = null;
        for (var attempt = 0; attempt <= MAX_SLICE_REWORK_ROUNDS; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var implStageAttempt = await _stateStore.BeginAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow, implStage,
                TaskWorkflowActor.Agent, targetSha, $"Resolving integration conflict on `{task.Current.TargetBranch}`.",
                devRole, cancellationToken)
                .ConfigureAwait(false);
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
                _ = await _stateStore.CompleteAndAdvanceAsync(
                    implStageAttempt, checkout,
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
                _ = await _stateStore.CompleteAndAdvanceAsync(
                    implStageAttempt, checkout,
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
                return false;
            }

            var commitMessage = string.IsNullOrWhiteSpace(devPayload.CommitMessage)
                ? $"merge(task-&{task.Id}): resolve conflict with {task.Current.TargetBranch}"
                : devPayload.CommitMessage.Trim();
            await _stateStore.RequireRunningAsync(implStageAttempt, checkout, cancellationToken).ConfigureAwait(false);
            var commit = await _worktrees.CommitCheckpointAsync(
                worktree.WorktreePath, commitMessage, null, profile == TaskWorkflowProfile.Documentation,
                cancellationToken).ConfigureAwait(false);
            if (commit.FrameViolation is not null)
            {
                reviewFindings = commit.FrameViolation;
                _ = await _stateStore.CompleteAndAdvanceAsync(
                    implStageAttempt, checkout,
                    TaskWorkflowAttemptState.ChangesRequested, commit.FrameViolation, [], devResult, targetSha, cancellationToken)
                    .ConfigureAwait(false);
                continue;
            }

            var resolvedSha = string.IsNullOrWhiteSpace(commit.CommitSha)
                ? await _worktrees.ResolveHeadShaAsync(worktree.WorktreePath, targetSha, cancellationToken).ConfigureAwait(false)
                : commit.CommitSha;
            _ = await _stateStore.CompleteAndAdvanceAsync(
                implStageAttempt, checkout,
                TaskWorkflowAttemptState.Passed,
                $"Conflict resolved: {devPayload.Summary}",
                [new(TaskWorkflowEvidenceKind.Assessed, devPayload.Summary, resolvedSha, resolvedSha),],
                devResult, resolvedSha, cancellationToken).ConfigureAwait(false);

            var tempArtifactsDir = _artifactStore?.PrepareVerificationDirectory(checkout, task.Id);
            var verifyRequest = new TaskVerificationRequest(
                projectStateId,
                worktree.WorktreePath,
                targetSha,
                resolvedSha,
                profile,
                scopePaths,
                setup?.VerificationScriptPath,
                setup?.VerificationScriptBlobSha,
                RunScript: profile == TaskWorkflowProfile.CodeTdd
                    || (profile == TaskWorkflowProfile.Documentation
                        && setup?.VerificationScriptPresent == true
                        && !string.IsNullOrWhiteSpace(setup.VerificationScriptPath)),
                DeliveryArtifactsDirectory: tempArtifactsDir);

            (workflow, var verifyOutcome) = await _verification.ExecuteAsync(
                projectStateId, project, checkout, task.Id, workflow, verifyRequest, cancellationToken).ConfigureAwait(false);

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

            var reviewStageAttempt = await _stateStore.BeginAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow, reviewStage,
                TaskWorkflowActor.Agent, resolvedSha, "Auditing dual-preservation conflict resolution.",
                reviewRole, cancellationToken)
                .ConfigureAwait(false);
            RaiseWorkflowChanged(
                projectStateId, project, task.Id, reviewStage.Title,
                "Reviewing conflict resolution...");

            var (reviewResult, reviewPayload) = await ReadOnlyAgentReply.RequestAsync(
                reviewPrompt, reviewSchema, AgentReviewJsonContext.Default.TaskReviewPayload,
                async request =>
                {
                    await _stateStore.RequireRunningAsync(reviewStageAttempt, checkout, cancellationToken).ConfigureAwait(false);
                    return await _agents.ExecuteStageAsync(reviewPermit, request, null, reviewSchema, null, reviewRole, cancellationToken)
                        .ConfigureAwait(false);
                }, ValidateReview, cancellationToken).ConfigureAwait(false);
            if (reviewResult.Status == AgentRunStatus.Canceled || cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            if (reviewPayload is null)
            {
                var err = reviewResult.Diagnostic ?? $"Conflict review ended with status {reviewResult.Status}.";
                _ = await _stateStore.CompleteAndAdvanceAsync(
                    reviewStageAttempt, checkout,
                    TaskWorkflowAttemptState.Failed, err, [], reviewResult, resolvedSha, cancellationToken)
                    .ConfigureAwait(false);
                return false;
            }

            sessionScope.Track(reviewResult, worktree.WorktreePath);

            var verdict = reviewPayload.Verdict.Trim().ToUpperInvariant();
            if (verdict == "APPROVED")
            {
                var evidence = new TaskWorkflowEvidence(
                    TaskWorkflowEvidenceKind.Assessed,
                    reviewPayload.Summary,
                    reviewResult.RunId ?? reviewResult.SessionId,
                    resolvedSha);
                _ = await _stateStore.CompleteAndAdvanceAsync(
                    reviewStageAttempt, checkout,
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

            var findingsText = ReviewPayloadFormatter.FormatFindingsMarkdown(reviewPayload);

            if (verdict == "SLICEREWORK")
            {
                reviewFindings = findingsText;
                _ = await _stateStore.CompleteAndAdvanceAsync(
                    reviewStageAttempt, checkout,
                    TaskWorkflowAttemptState.ChangesRequested, reviewPayload.Summary,
                    [new(TaskWorkflowEvidenceKind.Assessed, findingsText, reviewResult.RunId ?? reviewResult.SessionId, resolvedSha),],
                    reviewResult, resolvedSha, cancellationToken).ConfigureAwait(false);
                continue;
            }

            _ = await _stateStore.CompleteAndAdvanceAsync(
                reviewStageAttempt, checkout,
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
            return false;
        }

        var exhaustedMsg = reviewFindings ?? "Conflict resolution rework budget exhausted. Owner judgment required.";
        await _stateStore.SettleNeedsInputAsync(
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