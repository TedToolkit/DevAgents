// -----------------------------------------------------------------------
// <copyright file="TaskPreparationService.QueueAndValidation.cs" company="TedToolkit">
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
    private const int MAX_RECENT_OUTCOMES = 10;

    private readonly Lock _queueGate = new();

    private readonly List<QueuedPreparationEntry> _queuedEntries = [];

    private readonly List<PreparationQueueOutcome> _recentOutcomes = [];

    private bool _queueWorkerActive;

    public event EventHandler<PreparationQueueChangedEventArgs>? PreparationQueueChanged;

    public PreparationQueueSnapshot PreparationQueue
    {
        get
        {
            lock (_queueGate)
            {
                return BuildQueueSnapshotLocked();
            }
        }
    }

    public Guid EnqueuePreparation(
        string? root,
        Guid? projectStateId,
        RepositoryIdentity project,
        string projectName,
        IReadOnlyList<TaskIssueSelection> selection,
        bool queue,
        TaskPreparationGranularity granularity)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(selection);
        var entry = new QueuedPreparationEntry(
            Guid.NewGuid(),
            root,
            projectStateId,
            project,
            string.IsNullOrWhiteSpace(projectName) ? $"#{project.RepositoryId}" : projectName,
            selection.ToArray(),
            queue,
            granularity,
            time.GetUtcNow());
        PreparationQueueSnapshot snapshot;
        bool startWorker;
        lock (_queueGate)
        {
            _queuedEntries.Add(entry);
            startWorker = !_queueWorkerActive;
            _queueWorkerActive = true;
            snapshot = BuildQueueSnapshotLocked();
        }

        PreparationQueueChanged?.Invoke(this, new(snapshot));
        if (logger is not null)
        {
            LogPrepareEnqueued(logger, entry.RequestId, entry.ProjectName, entry.Sources.Count, queue, granularity);
        }

        if (startWorker)
        {
            _ = ProcessPreparationQueueAsync();
        }

        return entry.RequestId;
    }

    public bool CancelQueuedPreparation(Guid requestId)
    {
        PreparationQueueSnapshot? snapshot = null;
        QueuedPreparationEntry? target;
        lock (_queueGate)
        {
            target = _queuedEntries.FirstOrDefault(item => item.RequestId == requestId);
            if (target is null)
            {
                return false;
            }

            if (!target.IsRunning)
            {
                _queuedEntries.Remove(target);
                snapshot = BuildQueueSnapshotLocked();
            }
        }

        target.Cancellation.Cancel();
        if (snapshot is null)
        {
            return true;
        }

        PreparationQueueChanged?.Invoke(this, new(snapshot));
        _ = PublishPreparationCanceledAsync(target.Root, target.ProjectStateId, target.Project, target.ProjectName,
            target.Sources.Count, CancellationToken.None);
        return true;
    }

    public void ClearRecentPreparationOutcomes()
    {
        PreparationQueueSnapshot snapshot;
        lock (_queueGate)
        {
            if (_recentOutcomes.Count == 0)
            {
                return;
            }

            _recentOutcomes.Clear();
            snapshot = BuildQueueSnapshotLocked();
        }

        PreparationQueueChanged?.Invoke(this, new(snapshot));
    }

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

    private async Task PublishTaskValidationActivityAsync(Guid projectStateId, RepositoryIdentity project, PreparedTask task,
        TaskValidationResult validation, CancellationToken cancellationToken)
    {
        if (activity is null)
        {
            return;
        }

        var key = $"task-validation:{projectStateId}:{task.Id}";
        var target = AgentActivityPublisher.CreateTarget(
            workspace.State,
            project,
            projectStateId,
            ProjectObjectKind.Task,
            task.Id);
        if (validation.IsComplete)
        {
            await AgentActivityPublisher.TryPublishAsync(
                activity,
                AgentActivityRole.Planner,
                AgentActivityEventKind.TaskValidationPassed,
                AgentActivityAttention.Informational,
                target,
                time,
                subjectTitle: task.Current.Title,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return;
        }

        await AgentActivityPublisher.TryPublishAsync(
            activity,
            AgentActivityRole.Planner,
            AgentActivityEventKind.TaskValidationNeedsConfirmation,
            AgentActivityAttention.ActionRequired,
            target,
            time,
            replacementKey: key,
            subjectTitle: task.Current.Title,
            count: validation.Issues.Count,
            cancellationToken: cancellationToken).ConfigureAwait(false);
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

    public async Task<PreparedTask> CreateManualTaskAsync(
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        TaskCreateRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(request);
        var (location, registration) = await ResolveLocalProjectLocationAsync(root, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        var targetBranch = string.IsNullOrWhiteSpace(request.TargetBranch)
            ? registration.LastKnownDefaultBranch
            : request.TargetBranch.Trim();
        var planningRevision = "manual-draft";
        TaskWorkspaceContext? context = null;
        if (request.LinkedIssues is { Count: > 0, } linked)
        {
            var activeLocation = ProjectLocation(workspace.State, project);
            if (activeLocation.ProjectStateId != projectStateId || !WorkspacePaths.SamePath(root, workspace.State.Root))
            {
                throw new InvalidOperationException("The selected Project changed. Reopen the Project before creating a Task.");
            }

            context = await workspace.CaptureTaskContextAsync(project, linked, cancellationToken, targetBranch).ConfigureAwait(false);
            if ((context.WorkspaceId, context.Registration.ProjectStateId, context.WorkingDirectory) != activeLocation)
            {
                throw new InvalidOperationException("The selected Workspace changed.");
            }

            if (!string.IsNullOrWhiteSpace(context.Target.Revision))
            {
                planningRevision = context.Target.Revision;
            }
        }

        var draft = new TaskDefinition(
            1,
            string.IsNullOrWhiteSpace(request.Kind) ? "Development" : request.Kind.Trim(),
            string.IsNullOrWhiteSpace(request.Title) ? "Untitled Task" : request.Title.Trim(),
            request.Objective?.Trim() ?? "",
            request.Context?.Trim() ?? "",
            request.Scope?.Where(item => !string.IsNullOrWhiteSpace(item)).Select(item => item.Trim()).ToArray()
                ?? Array.Empty<string>(),
            request.Constraints?.Where(item => !string.IsNullOrWhiteSpace(item)).Select(item => item.Trim()).ToArray()
                ?? Array.Empty<string>(),
            request.AcceptanceCriteria?.ToArray() ?? Array.Empty<TaskCriterion>(),
            targetBranch,
            planningRevision,
            [],
            [],
            request.Deliverable?.Trim() ?? "",
            request.DeliveryMode,
            IsManual: true,
            WorktreeBranch: string.IsNullOrWhiteSpace(request.WorktreeBranch) ? null : request.WorktreeBranch.Trim());
        var validation = TaskCompletenessEvaluator.EvaluateDeterministic(draft);
        if (!validation.IsComplete)
        {
            draft = draft with { ConfirmationItems = validation.Issues, };
        }

        var claim = await store.BeginUnitOfWorkAsync(location.ProjectStateId, project, location.Checkout, cancellationToken)
            .ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var scope = new ChatContext(location.ProjectStateId, project);
        var contextDigest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"{project.RepositoryId}|{targetBranch}|{planningRevision}")));
        if (context is not null)
        {
            await workspace.CommitTaskContextAsync(context,
                new Dictionary<string, string>(StringComparer.Ordinal) { [targetBranch] = planningRevision, },
                cancellation => claim.AdmitAsync(VerifiedTaskAdmission.CreateManualTask(
                    claim.Data, draft, scope, contextDigest, time.GetUtcNow()), cancellation),
                cancellationToken, null).ConfigureAwait(false);
        }
        else
        {
            await claim.AdmitAsync(VerifiedTaskAdmission.CreateManualTask(
                claim.Data, draft, scope, contextDigest, time.GetUtcNow()), cancellationToken).ConfigureAwait(false);
        }

        return claim.Data.Tasks[^1];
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

    private async Task ProcessPreparationQueueAsync()
    {
        var restart = false;
        try
        {
            while (true)
            {
                QueuedPreparationEntry? next;
                PreparationQueueSnapshot snapshot;
                lock (_queueGate)
                {
                    next = _queuedEntries.FirstOrDefault(item => !item.Cancellation.IsCancellationRequested);
                    if (next is null)
                    {
                        _queuedEntries.Clear();
                        _queueWorkerActive = false;
                        snapshot = BuildQueueSnapshotLocked();
                        PreparationQueueChanged?.Invoke(this, new(snapshot));
                        return;
                    }

                    next.IsRunning = true;
                    next.StartedAt = time.GetUtcNow();
                    snapshot = BuildQueueSnapshotLocked();
                }

                PreparationQueueChanged?.Invoke(this, new(snapshot));
                PreparationQueueOutcome? outcome = null;
                try
                {
                    IReadOnlyList<TaskPreparation> results;
                    if (next.Root is not null && next.ProjectStateId is { } projectStateId)
                    {
                        results = await PrepareInWorkspaceCoreAsync(next.Root, projectStateId, next.Project, next.Sources,
                            next.Queue, true, next.Granularity, next.Cancellation.Token, emitDraftTaskOnFailure: true)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        results = await PrepareAtLocationAsync(next.Project, ProjectLocation(workspace.State, next.Project),
                            next.Sources, next.Queue, true, next.Granularity, next.Cancellation.Token,
                            emitDraftTaskOnFailure: true).ConfigureAwait(false);
                    }

                    var primary = results.FirstOrDefault(item => item.Status is PreparationStatus.Failed or PreparationStatus.Interrupted)
                        ?? (results.Count > 0 ? results[0] : null);
                    var totalTasks = results.Sum(item => item.TaskIds.Count);
                    var effectiveStatus = primary?.Status ?? PreparationStatus.Prepared;
                    if (totalTasks > 0 && effectiveStatus == PreparationStatus.Failed)
                    {
                        effectiveStatus = PreparationStatus.NeedsInput;
                    }

                    outcome = new(
                        next.RequestId,
                        next.ProjectName,
                        effectiveStatus,
                        totalTasks,
                        primary?.Diagnostic,
                        time.GetUtcNow());
                    if (logger is not null)
                    {
                        LogPrepareCompleted(logger, next.RequestId, next.ProjectName, outcome.Status, totalTasks,
                            outcome.Diagnostic ?? "none");
                    }
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    var status = exception is OperationCanceledException ? PreparationStatus.Interrupted : PreparationStatus.Failed;
                    outcome = new(next.RequestId, next.ProjectName, status, 0, exception.Message, time.GetUtcNow());
                    if (logger is not null)
                    {
                        LogPrepareBackgroundEnded(logger, exception, next.RequestId, next.ProjectName, status, exception.Message);
                    }

                    if (exception is OperationCanceledException)
                    {
                        await PublishPreparationCanceledAsync(next.Root, next.ProjectStateId, next.Project, next.ProjectName,
                            next.Sources.Count, CancellationToken.None).ConfigureAwait(false);
                    }
                }
                finally
                {
                    PreparationQueueSnapshot doneSnapshot;
                    lock (_queueGate)
                    {
                        _queuedEntries.Remove(next);
                        if (outcome is not null)
                        {
                            _recentOutcomes.Insert(0, outcome);
                            if (_recentOutcomes.Count > MAX_RECENT_OUTCOMES)
                            {
                                _recentOutcomes.RemoveRange(MAX_RECENT_OUTCOMES, _recentOutcomes.Count - MAX_RECENT_OUTCOMES);
                            }
                        }

                        doneSnapshot = BuildQueueSnapshotLocked();
                    }

                    next.Cancellation.Dispose();
                    PreparationQueueChanged?.Invoke(this, new(doneSnapshot));
                }
            }
        }
        finally
        {
            lock (_queueGate)
            {
                _queueWorkerActive = false;
                if (_queuedEntries.Count > 0)
                {
                    _queueWorkerActive = true;
                    restart = true;
                }
            }

            if (restart)
            {
                _ = ProcessPreparationQueueAsync();
            }
        }
    }

    private PreparationQueueSnapshot BuildQueueSnapshotLocked()
    {
        var items = _queuedEntries.Select(item => new PreparationQueueItem(
            item.RequestId,
            item.ProjectName,
            item.Project,
            item.Sources,
            item.Queue,
            item.Granularity,
            item.IsRunning,
            item.EnqueuedAt,
            item.StartedAt)).ToArray();
        var running = items.Count(item => item.IsRunning);
        return new(running, items.Length - running, items, _recentOutcomes.ToArray());
    }

    private sealed class QueuedPreparationEntry(
        Guid requestId,
        string? root,
        Guid? projectStateId,
        RepositoryIdentity project,
        string projectName,
        IReadOnlyList<TaskIssueSelection> sources,
        bool queue,
        TaskPreparationGranularity granularity,
        DateTimeOffset enqueuedAt)
    {
        public Guid RequestId { get; } = requestId;

        public string? Root { get; } = root;

        public Guid? ProjectStateId { get; } = projectStateId;

        public RepositoryIdentity Project { get; } = project;

        public string ProjectName { get; } = projectName;

        public IReadOnlyList<TaskIssueSelection> Sources { get; } = sources;

        public bool Queue { get; } = queue;

        public TaskPreparationGranularity Granularity { get; } = granularity;

        public DateTimeOffset EnqueuedAt { get; } = enqueuedAt;

        public bool IsRunning { get; set; }

        public DateTimeOffset? StartedAt { get; set; }

        public CancellationTokenSource Cancellation { get; } = new();
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Enqueued Prepare request {RequestId} for {ProjectName} ({Count} issue(s), queue={Queue}, granularity={Granularity}).")]
    private static partial void LogPrepareEnqueued(ILogger logger, Guid requestId, string projectName, int count,
        bool queue, TaskPreparationGranularity granularity);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Starting Prepare for {Project} on branch {Branch} ({Count} issue(s), granularity={Granularity}, language={Language}, roleRuntime={Runtime}, model={Model}).")]
    private static partial void LogPrepareStarted(ILogger logger, string project, string branch, int count,
        TaskPreparationGranularity granularity, string language, string runtime, string model);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Prepare failed for {Project}: {Message}")]
    private static partial void LogPrepareFailed(ILogger logger, Exception exception, string project, string message);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Completed Prepare request {RequestId} for {ProjectName}: status={Status}, tasks={TaskCount}, diagnostic={Diagnostic}.")]
    private static partial void LogPrepareCompleted(ILogger logger, Guid requestId, string projectName,
        PreparationStatus status, int taskCount, string diagnostic);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Background Prepare request {RequestId} for {ProjectName} ended with {Status}: {Message}")]
    private static partial void LogPrepareBackgroundEnded(ILogger logger, Exception exception, Guid requestId,
        string projectName, PreparationStatus status, string message);
}