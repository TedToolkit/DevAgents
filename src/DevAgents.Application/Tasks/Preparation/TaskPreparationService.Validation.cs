// -----------------------------------------------------------------------
// <copyright file="TaskPreparationService.Validation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Agents;
using DevAgents.Agents.Evaluators;
using DevAgents.Agents.Validation;
using DevAgents.Application.Activity;
using DevAgents.Application.Agents;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Workspaces;

using Microsoft.Extensions.Logging;

namespace DevAgents.Application.Tasks;

public sealed partial class TaskPreparationService
{
    public async Task<TaskValidationResult> ValidateTaskAsync(
        string root, Guid projectStateId, RepositoryIdentity project, int id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = (projectStateId, id);
        if (!_validating.TryAdd(key, 0))
        {
            return new(false, "Task validation is already running.", [], false, AlreadyRunning: true);
        }

        try
        {
            return await ValidateCoreAsync(root, projectStateId, project, id, null, null, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _validating.TryRemove(key, out _);
        }
    }

    private async Task<TaskValidationResult> ValidateQueuedTaskAsync(
        string root, Guid projectStateId, RepositoryIdentity project, PreparedTask task, Func<Task> enterExecution,
        CancellationToken cancellationToken)
    {
        if (WorkspacePaths.SamePath(root, workspace.State.Root) || task.Current.Sources.Count == 0)
        {
            return await ValidateCoreAsync(root, projectStateId, project, task.Id, task, enterExecution, cancellationToken)
                .ConfigureAwait(false);
        }

        using var catalog = workspace.CreateCatalogWorkspace();
        try
        {
            await catalog.OpenCatalogAsync(root, cancellationToken, honorCachedInterval: true).ConfigureAwait(false);
            var service = new TaskPreparationService(catalog, store, agents, time, managedIssues?.ForWorkspace(catalog),
                appearance, logger, activity, workflowCoordinator);
            return await service.ValidateCoreAsync(root, projectStateId, project, task.Id, task, enterExecution, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            await catalog.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task<TaskValidationResult> ValidateCoreAsync(
        string root, Guid projectStateId, RepositoryIdentity project, int id, PreparedTask? queued,
        Func<Task>? enterExecution, CancellationToken cancellationToken)
    {
        var (location, registration) = await ResolveLocalProjectLocationAsync(root, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        TaskBranchContext? target = null;
        TaskWorkspaceContext? verifiedContext = null;
        if (queued is not null)
        {
            if (queued.Current.Sources.Count > 0)
            {
                await workspace.EnsureTaskIssuesFreshAsync(projectStateId, project, cancellationToken).ConfigureAwait(false);
            }

            await enterExecution!().ConfigureAwait(false);
            var data = await store.ReadAsync(projectStateId, project, location.Checkout, cancellationToken).ConfigureAwait(false);
            var current = data.Tasks.Single(item => item.Id == id);
            if (current.ControlHistory?[^1] != queued.ControlHistory?[^1] || !CanDispatch(current, data.Tasks))
            {
                return new(false, "The Task is no longer ready.", [], false);
            }

            if (queued.Current.Sources.Count > 0)
            {
                verifiedContext = await VerifyPreparedSourcesAsync(location, registration, current, data, cancellationToken)
                    .ConfigureAwait(false);
                target = verifiedContext.Target;
            }
        }

        var started = time.GetUtcNow();
        PreparedTask taskSnapshot;
        string sourceContext;
        WorkflowAttemptHandle attempt;
        string workingDirectory;

        var startClaim = await store.BeginUnitOfWorkAsync(location.ProjectStateId, project, location.Checkout, cancellationToken)
            .ConfigureAwait(false);
        await using (startClaim.ConfigureAwait(false))
        {
            var task = startClaim.Data.Tasks.SingleOrDefault(item => item.Id == id)
                ?? throw new InvalidOperationException("The selected Task no longer exists.");
            if (task.IsArchived)
            {
                throw new InvalidOperationException("Archived Tasks cannot be validated.");
            }

            if (queued is not null)
            {
                if (queued.Current.Revision != task.Current.Revision || queued.ControlHistory?[^1] != task.ControlHistory?[^1]
                    || !CanDispatch(task, startClaim.Data.Tasks))
                {
                    return new(false, "The Task was changed while waiting.", [], false);
                }

                var proof = TaskWorkflowStateStore.LatestValidation(task);
                if (proof?.State == TaskWorkflowAttemptState.Passed
                    && (target is null || proof.CandidateRevision == target.Revision || task.Delivery is not null))
                {
                    return new(true, "Reused current validation.", [], false, ReusedCachedProof: true);
                }
            }

            var layer1 = TaskCompletenessEvaluator.EvaluateDeterministic(task.Current, includeExistingConfirmationItems: false);
            var prereqState = TaskPrerequisiteState.Evaluate(task, startClaim.Data.Tasks);
            var combinedIssues = layer1.Issues.Concat(prereqState.BuildCancelledConfirmationItems()).ToArray();
            if (combinedIssues.Length > 0)
            {
                var summary = prereqState.HasCancelledPrerequisites
                    ? prereqState.FormatCancelledBlocker()!
                    : layer1.Summary;
                var layer1Result = new TaskValidationResult(false, summary, combinedIssues, UsedAiReview: false);
                await RecordValidationAttemptAsync(
                    startClaim, location, task, layer1Result, started, null, cancellationToken).ConfigureAwait(false);
                await PublishTaskValidationActivityAsync(location.ProjectStateId, project, task, layer1Result, cancellationToken)
                    .ConfigureAwait(false);
                return layer1Result;
            }

            if (queued is null && !task.Current.IsManual && task.Current.Sources.Count > 0
                && task.Current.ConfirmationItems is { Count: > 0, }
                && managedIssues is not null && WorkspacePaths.SamePath(root, workspace.State.Root))
            {
                verifiedContext = await VerifyPreparedSourcesAsync(location, registration, task, startClaim.Data, cancellationToken)
                    .ConfigureAwait(false);
                target = verifiedContext.Target;
            }

            workingDirectory = location.Checkout;
            if (!task.Current.IsManual && task.Current.Sources.Count > 0
                && task.Current.Revision == 1
                && task.Current.ConfirmationItems is not { Count: > 0, }
                && WorkspacePaths.SamePath(root, workspace.State.Root))
            {
                var hasPriorValidationFailure = task.WorkflowRevisions?.Any(rev =>
                    rev.DefinitionRevision == task.Current.Revision
                    && rev.Stages.Any(stage => stage.Kind == TaskWorkflowStageKind.Validation
                        && stage.Attempts.Any(attempt =>
                            attempt.State is TaskWorkflowAttemptState.Failed or TaskWorkflowAttemptState.NeedsInput)))
                    == true;
                if (!hasPriorValidationFailure)
                {
                    target ??= (await CaptureTaskTargetAsync(location, project, task, cancellationToken).ConfigureAwait(false)).Branch;
                    if (target.Revision == task.Current.PlanningRevision)
                    {
                        var cached = new TaskValidationResult(true, "Reused validated Prepare completeness proof.", [],
                            UsedAiReview: false, ReusedCachedProof: true);
                        await RecordValidationAttemptAsync(
                            startClaim, location, task, cached, started, null, cancellationToken).ConfigureAwait(false);
                        await ResolveTaskPreparationAttentionAsync(
                            location.ProjectStateId, startClaim.Data.Preparations, task.Id, cancellationToken).ConfigureAwait(false);
                        await PublishTaskValidationActivityAsync(location.ProjectStateId, project, task, cached, cancellationToken)
                            .ConfigureAwait(false);
                        return cached;
                    }
                }
            }

            await workspace.ReloadScopeOverridesAsync(cancellationToken).ConfigureAwait(false);
            var roleAssignment = workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Validation)
                ?? workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Prepare);
            var (expectedRuntime, expectedModel, expectedEffort) = agents.PreviewExecutor(roleAssignment);
            attempt = await AppendRunningValidationAttemptAsync(
                startClaim, task, target?.Revision ?? task.Current.PlanningRevision, started, expectedRuntime, expectedModel,
                expectedEffort, cancellationToken).ConfigureAwait(false);
            taskSnapshot = startClaim.Data.Tasks.Single(item => item.Id == id);
            sourceContext = startClaim.Data.SourceContext(taskSnapshot);
        }

        AgentRunResult? result = null;
        TaskValidationResult validation;
        var committed = false;
        try
        {
            workflowCoordinator?.NotifyWorkflowChanged(
                location.ProjectStateId, project, id, "Task Completeness Validation", "Validating Task definition...");
            var validationCheckout = target is null ? null
                : await workspace.OpenPlanningCheckoutAsync(workingDirectory, target.Revision, cancellationToken).ConfigureAwait(false);
            await using var checkoutLifetime = ((IAsyncDisposable?)validationCheckout ?? Stream.Null).ConfigureAwait(false);
            var outputLanguage = ResolveProjectOutputLanguage(project);
            var prompt = TaskValidationPromptBuilder.Build(
                taskSnapshot.Current with { PlanningRevision = attempt.Started.CandidateRevision!, }, outputLanguage) + sourceContext;
            var schema = StrictJsonSchemaBuilder.Build(AgentValidationJsonContext.Default.TaskValidationResponse);
            var roleAssignment = workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Validation)
                ?? workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Prepare);
            var (run, parsed) = await ReadOnlyAgentReply.RequestAsync(
                prompt, schema, AgentValidationJsonContext.Default.TaskValidationResponse,
                request => agents.AnalyzeAsync(validationCheckout?.Directory ?? workingDirectory, request, null, schema, null,
                    cancellationToken, usesInteractiveSlot: false, roleAssignment: roleAssignment,
                    priority: AgentExecutionPriority.UserAction),
                static response => string.IsNullOrWhiteSpace(response.Summary)
                    ? "Supply $.isComplete, $.summary and $.issues." : null, cancellationToken).ConfigureAwait(false);
            result = run;
            if (parsed is null)
            {
                _ = RequireStructuredResponse(result, stageLabel: "Task completeness validation");
                throw new InvalidDataException("The Validation agent returned no structured validation response.");
            }

            var issues = parsed.Issues?.Where(item => item is not null && !string.IsNullOrWhiteSpace(item.Question)).ToArray()
                ?? Array.Empty<TaskConfirmationItem>();
            validation = new(parsed.IsComplete && issues.Length == 0, parsed.Summary, issues, UsedAiReview: true);

            cancellationToken.ThrowIfCancellationRequested();
            var finishClaim = await store.BeginUnitOfWorkAsync(location.ProjectStateId, project, location.Checkout, cancellationToken)
                .ConfigureAwait(false);
            await using (finishClaim.ConfigureAwait(false))
            {
                await SettleRunningValidationAttemptAsync(
                    finishClaim, attempt, validation,
                    validation.IsComplete ? TaskWorkflowAttemptState.Passed : TaskWorkflowAttemptState.NeedsInput,
                    result, cancellationToken).ConfigureAwait(false);
                committed = true;
                await ApplyValidationConfirmationsAsync(finishClaim, location, id, validation, cancellationToken, verifiedContext)
                    .ConfigureAwait(false);
                if (validation.IsComplete)
                {
                    await ResolveTaskPreparationAttentionAsync(
                        location.ProjectStateId, finishClaim.Data.Preparations, id, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (!committed && ex is not OutOfMemoryException
            and not WorkflowAttemptException { OwnerCancelled: false, })
        {
            var claim = await store.BeginUnitOfWorkAsync(
                location.ProjectStateId, project, location.Checkout, CancellationToken.None).ConfigureAwait(false);
            string reason;
            await using (claim.ConfigureAwait(false))
            {
                var interrupted = ex is OperationCanceledException || cancellationToken.IsCancellationRequested
                    || claim.Data.Tasks.Any(item => item.Id == id && item.LastControlAction == TaskControlAction.Cancel);
                reason = interrupted ? "Validation interrupted." : ex.Message;
                await SettleRunningValidationAttemptAsync(
                    claim, attempt, new(false, reason, [], UsedAiReview: true),
                    interrupted ? TaskWorkflowAttemptState.Interrupted : TaskWorkflowAttemptState.Failed,
                    result, CancellationToken.None).ConfigureAwait(false);
            }

            workflowCoordinator?.NotifyWorkflowChanged(
                location.ProjectStateId, project, id, "Task Completeness Validation", reason);
            throw;
        }

        await PublishTaskValidationActivityAsync(location.ProjectStateId, project, taskSnapshot, validation, cancellationToken)
            .ConfigureAwait(false);
        workflowCoordinator?.NotifyWorkflowChanged(
            location.ProjectStateId, project, id, "Task Completeness Validation", validation.Summary);
        return validation;
    }

    private async Task<TaskWorkspaceContext> VerifyPreparedSourcesAsync(
        (Guid WorkspaceId, Guid ProjectStateId, string Checkout) location, ProjectRegistration registration,
        PreparedTask task, TaskProjectData data, CancellationToken cancellationToken,
        Func<TaskWorkspaceContext, CancellationToken, Task>? commit = null)
    {
        var dispatch = managedIssues is null ? null : TaskDispatchSources.Create(task, data, registration);
        var context = await workspace.CaptureTaskContextAsync(data.Project, task.Current.Sources.Select(item => item.Source)
            .ToArray(), cancellationToken, dispatchTarget: task.Current.TargetBranch, dispatchSources: dispatch).ConfigureAwait(false);
        if ((context.WorkspaceId, context.Registration.ProjectStateId, context.WorkingDirectory) != location
            || registration.ConnectionId != context.Registration.ConnectionId
            || registration.ConnectionAccountId != context.Registration.ConnectionAccountId)
        {
            throw new InvalidOperationException("The selected Workspace changed.");
        }

        var branch = context.Target;
        if (branch.Diagnostic is { } diagnostic)
        {
            throw new InvalidOperationException(diagnostic);
        }

        var definitions = await CurrentTaskDefinitionsAsync(data.Project, task.Current, data, true, cancellationToken,
            dispatch: dispatch).ConfigureAwait(false);
        var lease = managedIssues is null || definitions is null ? Stream.Null
            : await managedIssues.ClaimCurrentAsync(context, definitions, cancellationToken, dispatch: true).ConfigureAwait(false);
        await using var lifetime = lease.ConfigureAwait(false);
        await workspace.CommitTaskContextAsync(context, new Dictionary<string, string>() { [branch.Branch] = branch.Revision, },
            token => commit?.Invoke(context, token) ?? Task.CompletedTask, cancellationToken, Discussions(definitions), dispatch: true)
            .ConfigureAwait(false);
        return context;
    }

    private static bool CanDispatch(PreparedTask task, IReadOnlyList<PreparedTask> tasks)
    {
        var status = TaskStatusSnapshot.Resolve(task, tasks);
        return (Lifecycle.Create(status, TaskTransitions.Edges).CanFire(LifecycleTrigger.Dispatch)
                || status == TaskDisplayStatus.Delivering)
            && !task.IsArchived && task.LastControlAction == TaskControlAction.Start
            && task.ControlHistory![^1].DefinitionRevision == task.Current.Revision
            && task.Current.ConfirmationItems is not { Count: > 0, }
            && !TaskPrerequisiteState.Evaluate(task, tasks).HasBlockingPrerequisites;
    }

    private ResolvedOutputLanguage ResolveProjectOutputLanguage(RepositoryIdentity project)
    {
        return workspace.ResolveEffectiveOutputLanguage(project, appearance?.State.ResolvedCulture);
    }

    private static async Task<WorkflowAttemptHandle> AppendRunningValidationAttemptAsync(
        ITaskUnitOfWork claim,
        PreparedTask task,
        string revision,
        DateTimeOffset startedAt,
        RuntimeKind? runtime,
        string? modelId,
        string? reasoningEffort,
        CancellationToken cancellationToken)
    {
        var revisions = task.WorkflowRevisions?.ToList() ?? [];
        var attempt = new TaskWorkflowAttempt(
            1,
            TaskWorkflowAttemptState.Running,
            TaskWorkflowActor.Agent,
            startedAt,
            null,
            revision,
            "Validating Task definition.",
            [],
            runtime,
            modelId,
            null,
            null,
            reasoningEffort,
            AttemptId: Guid.NewGuid());
        var stage = new TaskWorkflowStage(1, "Task Completeness Validation", TaskWorkflowStageKind.Validation, [attempt,]);
        revisions.Add(new TaskWorkflowRevision(revisions.Count + 1, task.Current.Revision, [stage,], []));
        await TaskWorkflowStateStore.CommitTaskAsync(claim, task with { WorkflowRevisions = revisions, }, cancellationToken)
            .ConfigureAwait(false);
        return new(claim.Data.WorkspaceId, claim.Data.Project, task.Id, task.Current.Revision, revisions[^1].Revision, stage.Id, attempt);
    }

    private Task RecordValidationAttemptAsync(
        ITaskUnitOfWork claim,
        PreparedTask task,
        TaskValidationResult validation,
        in DateTimeOffset startedAt,
        AgentRunResult? runResult,
        in CancellationToken cancellationToken)
    {
        var location = ProjectLocation(workspace.State, claim.Data.Project);
        return RecordValidationAttemptAsync(claim, location, task, validation, startedAt, runResult, cancellationToken);
    }

    private async Task RecordValidationAttemptAsync(
        ITaskUnitOfWork claim,
        (Guid WorkspaceId, Guid ProjectStateId, string Checkout) location,
        PreparedTask task,
        TaskValidationResult validation,
        DateTimeOffset startedAt,
        AgentRunResult? runResult,
        CancellationToken cancellationToken, string? candidateRevision = null)
    {
        var finishedAt = time.GetUtcNow();
        var state = validation.IsComplete ? TaskWorkflowAttemptState.Passed : TaskWorkflowAttemptState.NeedsInput;
        var summary = validation.Summary;
        var evidenceKind = validation.UsedAiReview ? TaskWorkflowEvidenceKind.Assessed : TaskWorkflowEvidenceKind.Verified;
        var artifactRef = runResult?.RunId ?? runResult?.SessionId ?? $"validation-r{task.Current.Revision}";
        candidateRevision ??= task.Current.PlanningRevision;
        var item = new TaskWorkflowEvidence(evidenceKind, summary, artifactRef, candidateRevision);
        var evidence = new List<TaskWorkflowEvidence>() { item, };

        var revisions = task.WorkflowRevisions?.ToList() ?? [];
        var stage = new TaskWorkflowStage(1, "Task Completeness Validation", TaskWorkflowStageKind.Validation, []);
        var attemptNumber = stage.Attempts.Count + 1;
        var attempt = new TaskWorkflowAttempt(
            attemptNumber,
            state,
            validation.UsedAiReview ? TaskWorkflowActor.Agent : TaskWorkflowActor.Harness,
            startedAt,
            finishedAt,
            candidateRevision,
            summary,
            evidence,
            runResult?.Runtime,
            runResult?.ModelId,
            runResult?.SessionId,
            runResult?.RunId,
            runResult?.ReasoningEffort,
            runResult?.TokenUsage);
        stage = stage with { Attempts = [attempt,], };
        revisions.Add(new TaskWorkflowRevision(revisions.Count + 1, task.Current.Revision, [stage,], []));

        var updatedTask = task with { WorkflowRevisions = revisions, };
        if (!validation.IsComplete && updatedTask.QueueOrder is not null
            && updatedTask.LastControlAction != TaskControlAction.Pause)
        {
            updatedTask = AddControlEvent(updatedTask, TaskControlAction.Pause);
        }

        await TaskWorkflowStateStore.CommitTaskAsync(claim, updatedTask, cancellationToken).ConfigureAwait(false);

        if (validation.IsComplete)
        {
            return;
        }

        await ApplyValidationConfirmationsAsync(claim, location, task.Id, validation, cancellationToken).ConfigureAwait(false);
    }

    private async Task SettleRunningValidationAttemptAsync(
        ITaskUnitOfWork claim,
        WorkflowAttemptHandle handle,
        TaskValidationResult validation,
        TaskWorkflowAttemptState terminalState,
        AgentRunResult? runResult,
        CancellationToken cancellationToken)
    {
        var (task, workflow, stage) = handle.Resolve(claim.Data, terminalState);
        if (task.IsDone || stage.Attempts[^1].State != TaskWorkflowAttemptState.Running)
        {
            throw handle.Rejected("Validation is no longer active");
        }

        var artifactRef = runResult?.RunId ?? runResult?.SessionId ?? $"validation-r{task.Current.Revision}";
        var evidence = new TaskWorkflowEvidence(TaskWorkflowEvidenceKind.Assessed, validation.Summary, artifactRef,
            handle.Started.CandidateRevision);
        var settled = TaskWorkflowStateStore.FinishAttempt(handle.Started, terminalState, validation.Summary, [evidence,],
            runResult, handle.Started.CandidateRevision, time.GetUtcNow());
        var updated = TaskWorkflowStateStore.UpdateStageInRevision(workflow, stage.Id,
            s => TaskWorkflowStateStore.ReplaceLastAttempt(s, settled));
        var updatedTask = TaskWorkflowStateStore.ReplaceWorkflowRevision(task, updated);
        if (terminalState == TaskWorkflowAttemptState.NeedsInput && updatedTask.QueueOrder is not null
            && updatedTask.LastControlAction != TaskControlAction.Pause)
        {
            updatedTask = AddControlEvent(updatedTask, TaskControlAction.Pause);
        }

        await TaskWorkflowStateStore.CommitTaskAsync(claim, updatedTask, cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyValidationConfirmationsAsync(
        ITaskUnitOfWork claim,
        (Guid WorkspaceId, Guid ProjectStateId, string Checkout) location,
        int taskId,
        TaskValidationResult validation,
        CancellationToken cancellationToken, TaskWorkspaceContext? verifiedContext = null)
    {
        var refreshedTask = claim.Data.Tasks.Single(existing => existing.Id == taskId);
        IReadOnlyList<TaskConfirmationItem>? targetConfirmations;
        bool shouldUpdateConfirmations;
        if (!validation.IsComplete && validation.Issues.Count > 0)
        {
            targetConfirmations = validation.Issues;
            shouldUpdateConfirmations = true;
        }
        else if (validation.IsComplete && refreshedTask.Current.ConfirmationItems is { Count: > 0, })
        {
            targetConfirmations = null;
            shouldUpdateConfirmations = true;
        }
        else
        {
            targetConfirmations = refreshedTask.Current.ConfirmationItems;
            shouldUpdateConfirmations = false;
        }

        if (!shouldUpdateConfirmations)
        {
            return;
        }

        var coalesce = VerifiedTaskAdmission.CanCoalesceHumanDraft(claim.Data, refreshedTask);
        var nextDef = refreshedTask.Current with
        {
            Revision = coalesce ? refreshedTask.Current.Revision : refreshedTask.Current.Revision + 1,
            ConfirmationItems = targetConfirmations,
        };
        if (!TaskDefinitionEditing.HasChanges(refreshedTask.Current, nextDef))
        {
            return;
        }

        var contextDigest = refreshedTask.Current.IsManual
            ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(
                    $"{claim.Data.Project.RepositoryId}|{nextDef.TargetBranch}|{nextDef.PlanningRevision}")))
            : await CaptureContextDigestAsync(location, claim.Data.Project, refreshedTask, verifiedContext, cancellationToken)
                .ConfigureAwait(false);
        var scope = new ChatContext(location.ProjectStateId, claim.Data.Project, TaskId: refreshedTask.Id);
        await claim.AdmitAsync(VerifiedTaskAdmission.CreateHumanRevision(
            claim.Data,
            refreshedTask,
            nextDef,
            scope,
            contextDigest,
            time.GetUtcNow(),
            inPlaceDraft: coalesce), cancellationToken).ConfigureAwait(false);

        if (!validation.IsComplete || nextDef.Revision == refreshedTask.Current.Revision)
        {
            return;
        }

        // Only the resolved questions changed. Preserve the original agent attempt and attest the cleaned revision for Start.
        var cleaned = claim.Data.Tasks.Single(item => item.Id == taskId);
        var proof = new TaskValidationResult(true, $"Reused validation of revision {refreshedTask.Current.Revision}.",
            [], UsedAiReview: false, ReusedCachedProof: true);
        await RecordValidationAttemptAsync(claim, location, cleaned, proof, time.GetUtcNow(), null, cancellationToken,
            verifiedContext?.Target.Revision).ConfigureAwait(false);
    }

    private async Task<string> CaptureContextDigestAsync(
        (Guid WorkspaceId, Guid ProjectStateId, string Checkout) location,
        RepositoryIdentity project,
        PreparedTask task,
        TaskWorkspaceContext? verifiedContext,
        CancellationToken cancellationToken)
    {
        if (verifiedContext is not null)
        {
            return TaskRevisionProof.ContextDigest(verifiedContext, task, verifiedContext.Target);
        }

        var (context, branch) = await CaptureTaskTargetAsync(location, project, task, cancellationToken).ConfigureAwait(false);
        return TaskRevisionProof.ContextDigest(context, task, branch);
    }

    public async Task<TaskFieldSuggestion> SuggestTaskFieldFixAsync(
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        int id,
        string affectedArea,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(affectedArea);
        var location = ProjectLocation(workspace.State, project);
        if (location.ProjectStateId != projectStateId || !WorkspacePaths.SamePath(root, workspace.State.Root))
        {
            throw new InvalidOperationException("The selected Project changed. Reopen the Task before requesting AI help.");
        }

        var data = await store.ReadAsync(location.ProjectStateId, project, location.Checkout, cancellationToken).ConfigureAwait(false);
        var task = data.Tasks.SingleOrDefault(item => item.Id == id)
            ?? throw new InvalidOperationException("The selected Task no longer exists.");
        var (context, _) = await CaptureTaskTargetAsync(location, project, task, cancellationToken).ConfigureAwait(false);

        await workspace.ReloadScopeOverridesAsync(cancellationToken).ConfigureAwait(false);
        var outputLanguage = ResolveProjectOutputLanguage(project);
        var fieldIssues = (task.Current.ConfirmationItems ?? [])
            .Where(item => string.Equals(item.AffectedArea, affectedArea, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var prompt = TaskFieldSuggestionPromptBuilder.Build(task.Current, affectedArea, fieldIssues, outputLanguage);
        var schema = TaskFieldSuggestionSchema.CreateSchema();
        var roleAssignment = workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Validation)
            ?? workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Prepare);
        var (result, parsed) = await ReadOnlyAgentReply.RequestAsync(prompt, schema, PlannerJsonContext.Default.TaskFieldSuggestionPayload,
            request => agents.AnalyzeAsync(context.WorkingDirectory, request, null, schema, null,
                cancellationToken, usesInteractiveSlot: false, roleAssignment: roleAssignment,
                priority: AgentExecutionPriority.UserAction),
            static response => response.Options is null ? "Supply $.options as an array." : null, cancellationToken).ConfigureAwait(false);
        if (parsed is null)
        {
            _ = RequireStructuredResponse(result, stageLabel: "Field suggestion");
            throw new InvalidDataException("The assistant returned no structured field suggestion.");
        }

        var options = (parsed.Options ?? [])
            .Where(item => item is not null && !string.IsNullOrWhiteSpace(item.Label))
            .Select(item => new TaskFieldSuggestionOption(
                item.Label,
                item.Rationale ?? "",
                item.SuggestedText,
                item.SuggestedList,
                item.SuggestedCriteria))
            .ToArray();
        return new(affectedArea, parsed.Explanation, options);
    }
}