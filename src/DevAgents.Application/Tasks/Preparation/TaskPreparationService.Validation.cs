// -----------------------------------------------------------------------
// <copyright file="TaskPreparationService.Validation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Schema;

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
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        int id,
        CancellationToken cancellationToken)
    {
        var location = await ResolveValidationLocationAsync(root, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);

        var started = time.GetUtcNow();
        PreparedTask taskSnapshot;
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

            if (task.Current.IsManual && task.Current.Sources.Count == 0)
            {
                workingDirectory = location.Checkout;
            }
            else
            {
                var (context, branch) = await CaptureTaskTargetAsync(location, project, task, cancellationToken).ConfigureAwait(false);
                workingDirectory = context.WorkingDirectory;

                var hasPriorValidationFailure = task.WorkflowRevisions?.Any(rev =>
                    rev.DefinitionRevision == task.Current.Revision
                    && rev.Stages.Any(stage => stage.Kind == TaskWorkflowStageKind.Validation
                        && stage.Attempts.Any(attempt =>
                            attempt.State is TaskWorkflowAttemptState.Failed or TaskWorkflowAttemptState.NeedsInput)))
                    == true;
                if (!task.Current.IsManual && task.Current.Revision == 1 && !hasPriorValidationFailure
                    && task.Current.ConfirmationItems is not { Count: > 0, }
                    && branch.Revision == task.Current.PlanningRevision)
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

            await workspace.ReloadScopeOverridesAsync(cancellationToken).ConfigureAwait(false);
            var roleAssignment = workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Validation)
                ?? workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Prepare);
            var (expectedRuntime, expectedModel, expectedEffort) = WorkspaceService.PreviewExecutor(roleAssignment);
            await AppendRunningValidationAttemptAsync(
                startClaim, task, started, expectedRuntime, expectedModel, expectedEffort, cancellationToken).ConfigureAwait(false);
            taskSnapshot = startClaim.Data.Tasks.Single(item => item.Id == id);
        }

        workflowCoordinator?.NotifyWorkflowChanged(
            location.ProjectStateId, project, id, "Task Completeness Validation", "Validating Task definition...");

        AgentRunResult? result = null;
        TaskValidationResult validation;
        try
        {
            var outputLanguage = ResolveProjectOutputLanguage(project);
            var prompt = TaskValidationPromptBuilder.Build(taskSnapshot.Current, outputLanguage);
            var schema = StrictJsonSchemaBuilder.Build(AgentValidationJsonContext.Default.TaskValidationResponse);
            var roleAssignment = workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Validation)
                ?? workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Prepare);
            result = await agents.AnalyzeAsync(
                workingDirectory, prompt, null, schema, null,
                cancellationToken, usesInteractiveSlot: false, roleAssignment: roleAssignment,
                priority: AgentExecutionPriority.UserAction).ConfigureAwait(false);
            RequireStructuredResponse(result, requirePassengerInspection: false, stageLabel: "Task completeness validation");
            var parsed = JsonSerializer.Deserialize(result.FinalResponse!, AgentValidationJsonContext.Default.TaskValidationResponse)
                ?? throw new InvalidDataException("The Validation agent returned no structured validation response.");

            var issues = parsed.Issues?.Where(item => item is not null && !string.IsNullOrWhiteSpace(item.Question)).ToArray()
                ?? Array.Empty<TaskConfirmationItem>();
            validation = new(parsed.IsComplete && issues.Length == 0, parsed.Summary, issues, UsedAiReview: true);
        }
        catch (OperationCanceledException)
        {
            var cancelClaim = await store.BeginUnitOfWorkAsync(
                location.ProjectStateId, project, location.Checkout, CancellationToken.None).ConfigureAwait(false);
            await using (cancelClaim.ConfigureAwait(false))
            {
                var current = cancelClaim.Data.Tasks.SingleOrDefault(item => item.Id == id);
                if (current is not null)
                {
                    await SettleRunningValidationAttemptAsync(
                        cancelClaim,
                        location,
                        current,
                        new(false, "Validation interrupted.", [], UsedAiReview: true),
                        TaskWorkflowAttemptState.Interrupted,
                        started,
                        result,
                        CancellationToken.None).ConfigureAwait(false);
                }
            }

            workflowCoordinator?.NotifyWorkflowChanged(
                location.ProjectStateId, project, id, "Task Completeness Validation", "Validation interrupted.");
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var failClaim = await store.BeginUnitOfWorkAsync(
                location.ProjectStateId, project, location.Checkout, CancellationToken.None).ConfigureAwait(false);
            await using (failClaim.ConfigureAwait(false))
            {
                var current = failClaim.Data.Tasks.SingleOrDefault(item => item.Id == id);
                if (current is not null)
                {
                    await SettleRunningValidationAttemptAsync(
                        failClaim,
                        location,
                        current,
                        new TaskValidationResult(false, ex.Message, [], UsedAiReview: true),
                        TaskWorkflowAttemptState.Failed,
                        started,
                        result,
                        CancellationToken.None).ConfigureAwait(false);
                }
            }

            workflowCoordinator?.NotifyWorkflowChanged(
                location.ProjectStateId, project, id, "Task Completeness Validation", ex.Message);
            throw;
        }

        var finishClaim = await store.BeginUnitOfWorkAsync(location.ProjectStateId, project, location.Checkout, cancellationToken)
            .ConfigureAwait(false);
        await using (finishClaim.ConfigureAwait(false))
        {
            var current = finishClaim.Data.Tasks.Single(item => item.Id == id);
            await SettleRunningValidationAttemptAsync(
                finishClaim,
                location,
                current,
                validation,
                validation.IsComplete ? TaskWorkflowAttemptState.Passed : TaskWorkflowAttemptState.NeedsInput,
                started,
                result,
                cancellationToken).ConfigureAwait(false);

            if (validation.IsComplete)
            {
                await ResolveTaskPreparationAttentionAsync(
                    location.ProjectStateId, finishClaim.Data.Preparations, current.Id, cancellationToken).ConfigureAwait(false);
            }
        }

        await PublishTaskValidationActivityAsync(location.ProjectStateId, project, taskSnapshot, validation, cancellationToken)
            .ConfigureAwait(false);
        workflowCoordinator?.NotifyWorkflowChanged(
            location.ProjectStateId, project, id, "Task Completeness Validation", validation.Summary);
        return validation;
    }

    private async Task<(Guid WorkspaceId, Guid ProjectStateId, string Checkout)> ResolveValidationLocationAsync(
        string root, Guid projectStateId, RepositoryIdentity project, CancellationToken cancellationToken)
    {
        var state = workspace.State;
        if (!string.IsNullOrWhiteSpace(state.Root) && WorkspacePaths.SamePath(root, state.Root))
        {
            var entry = state.Projects.FirstOrDefault(item => item.Registration.Identity == project);
            if (entry is not null && entry.Registration.ProjectStateId == projectStateId)
            {
                var workspaceId = state.Manifest?.WorkspaceId ?? entry.Registration.ProjectStateId;
                return (workspaceId, entry.Registration.ProjectStateId,
                    WorkspacePaths.Resolve(state.Root, entry.Registration.CheckoutPath));
            }
        }

        var preview = await workspace.ReadCatalogPreviewAsync(root, cancellationToken).ConfigureAwait(false);
        var registration = preview.Projects
            .Select(item => item.Project.Registration)
            .FirstOrDefault(item => item.Identity == project && item.ProjectStateId == projectStateId)
            ?? throw new InvalidOperationException("The selected Project changed. Reopen the Task before validating.");
        return (registration.ProjectStateId, registration.ProjectStateId, WorkspacePaths.Resolve(root, registration.CheckoutPath));
    }

    private ResolvedOutputLanguage ResolveProjectOutputLanguage(RepositoryIdentity project)
    {
        return workspace.ResolveEffectiveOutputLanguage(project, appearance?.State.ResolvedCulture);
    }

    private static async Task AppendRunningValidationAttemptAsync(
        ITaskUnitOfWork claim,
        PreparedTask task,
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
            task.Current.PlanningRevision,
            "Validating Task definition.",
            [],
            runtime,
            modelId,
            null,
            null,
            reasoningEffort);
        var stage = new TaskWorkflowStage(1, "Task Completeness Validation", TaskWorkflowStageKind.Validation, [attempt,]);
        revisions.Add(new TaskWorkflowRevision(revisions.Count + 1, task.Current.Revision, [stage,], []));
        var updatedData = claim.Data with
        {
            Tasks = claim.Data.Tasks.Select(existing => existing.Id == task.Id ? task with { WorkflowRevisions = revisions, } : existing)
                .ToArray(),
        };
        await claim.CommitAsync(updatedData, cancellationToken).ConfigureAwait(false);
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
        CancellationToken cancellationToken)
    {
        var finishedAt = time.GetUtcNow();
        var state = validation.IsComplete ? TaskWorkflowAttemptState.Passed : TaskWorkflowAttemptState.NeedsInput;
        var summary = validation.Summary;
        var evidenceKind = validation.UsedAiReview ? TaskWorkflowEvidenceKind.Assessed : TaskWorkflowEvidenceKind.Verified;
        var artifactRef = runResult?.RunId ?? runResult?.SessionId ?? $"validation-r{task.Current.Revision}";
        var item = new TaskWorkflowEvidence(evidenceKind, summary, artifactRef, task.Current.PlanningRevision);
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
            task.Current.PlanningRevision,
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

        var updatedData = claim.Data with
        {
            Tasks = claim.Data.Tasks.Select(existing => existing.Id == task.Id ? updatedTask : existing).ToArray(),
        };
        await claim.CommitAsync(updatedData, cancellationToken).ConfigureAwait(false);

        await ApplyValidationConfirmationsAsync(claim, location, task.Id, validation, cancellationToken).ConfigureAwait(false);
    }

    private async Task SettleRunningValidationAttemptAsync(
        ITaskUnitOfWork claim,
        (Guid WorkspaceId, Guid ProjectStateId, string Checkout) location,
        PreparedTask task,
        TaskValidationResult validation,
        TaskWorkflowAttemptState terminalState,
        DateTimeOffset startedAt,
        AgentRunResult? runResult,
        CancellationToken cancellationToken)
    {
        var finishedAt = time.GetUtcNow();
        var summary = validation.Summary;
        var evidenceKind = validation.UsedAiReview ? TaskWorkflowEvidenceKind.Assessed : TaskWorkflowEvidenceKind.Verified;
        var artifactRef = runResult?.RunId ?? runResult?.SessionId ?? $"validation-r{task.Current.Revision}";
        var item = new TaskWorkflowEvidence(evidenceKind, summary, artifactRef, task.Current.PlanningRevision);
        var evidence = new List<TaskWorkflowEvidence>() { item, };

        var revisions = task.WorkflowRevisions?.ToList() ?? [];
        if (revisions.Count > 0 && revisions[^1].Stages.LastOrDefault(s => s.Kind == TaskWorkflowStageKind.Validation) is { } existingStage
            && existingStage.Attempts is { Count: > 0, } && existingStage.Attempts[^1].State == TaskWorkflowAttemptState.Running)
        {
            var settledAttempt = existingStage.Attempts[^1] with
            {
                State = terminalState,
                FinishedAt = finishedAt,
                Summary = summary,
                Evidence = evidence,
                Runtime = runResult?.Runtime,
                ModelId = runResult?.ModelId,
                SessionId = runResult?.SessionId,
                RunId = runResult?.RunId,
                ReasoningEffort = runResult?.ReasoningEffort,
                TokenUsage = runResult?.TokenUsage,
            };
            var updatedStage = existingStage with
            {
                Attempts = [.. existingStage.Attempts.Take(existingStage.Attempts.Count - 1), settledAttempt,],
            };
            var latestRev = revisions[^1];
            revisions[^1] = latestRev with
            {
                Stages = latestRev.Stages.Select(s => s.Id == existingStage.Id ? updatedStage : s).ToArray(),
            };
        }
        else
        {
            var attempt = new TaskWorkflowAttempt(
                1,
                terminalState,
                validation.UsedAiReview ? TaskWorkflowActor.Agent : TaskWorkflowActor.Harness,
                startedAt,
                finishedAt,
                task.Current.PlanningRevision,
                summary,
                evidence,
                runResult?.Runtime,
                runResult?.ModelId,
                runResult?.SessionId,
                runResult?.RunId);
            var stage = new TaskWorkflowStage(1, "Task Completeness Validation", TaskWorkflowStageKind.Validation, [attempt,]);
            revisions.Add(new TaskWorkflowRevision(revisions.Count + 1, task.Current.Revision, [stage,], []));
        }

        var updatedTask = task with { WorkflowRevisions = revisions, };
        if (terminalState == TaskWorkflowAttemptState.NeedsInput && updatedTask.QueueOrder is not null
            && updatedTask.LastControlAction != TaskControlAction.Pause)
        {
            updatedTask = AddControlEvent(updatedTask, TaskControlAction.Pause);
        }

        var updatedData = claim.Data with
        {
            Tasks = claim.Data.Tasks.Select(existing => existing.Id == task.Id ? updatedTask : existing).ToArray(),
        };
        await claim.CommitAsync(updatedData, cancellationToken).ConfigureAwait(false);

        if (terminalState is not (TaskWorkflowAttemptState.Passed or TaskWorkflowAttemptState.NeedsInput))
        {
            return;
        }

        await ApplyValidationConfirmationsAsync(claim, location, task.Id, validation, cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyValidationConfirmationsAsync(
        ITaskUnitOfWork claim,
        (Guid WorkspaceId, Guid ProjectStateId, string Checkout) location,
        int taskId,
        TaskValidationResult validation,
        CancellationToken cancellationToken)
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
            : await CaptureContextDigestAsync(location, claim.Data.Project, refreshedTask, cancellationToken).ConfigureAwait(false);
        var scope = new ChatContext(location.ProjectStateId, claim.Data.Project, TaskId: refreshedTask.Id);
        await claim.AdmitAsync(VerifiedTaskAdmission.CreateHumanRevision(
            claim.Data,
            refreshedTask,
            nextDef,
            scope,
            contextDigest,
            time.GetUtcNow(),
            inPlaceDraft: coalesce), cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> CaptureContextDigestAsync(
        (Guid WorkspaceId, Guid ProjectStateId, string Checkout) location,
        RepositoryIdentity project,
        PreparedTask task,
        CancellationToken cancellationToken)
    {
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
        var result = await agents.AnalyzeAsync(context.WorkingDirectory, prompt, null, schema, null,
            cancellationToken, usesInteractiveSlot: false, roleAssignment: roleAssignment,
            priority: AgentExecutionPriority.UserAction).ConfigureAwait(false);
        RequireStructuredResponse(result, requirePassengerInspection: false, stageLabel: "Field suggestion");
        var parsed = JsonSerializer.Deserialize(result.FinalResponse!, PlannerJsonContext.Default.TaskFieldSuggestionPayload)
            ?? throw new InvalidDataException("The assistant returned no structured field suggestion.");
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