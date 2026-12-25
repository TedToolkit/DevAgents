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
        var location = ProjectLocation(workspace.State, project);
        if (location.ProjectStateId != projectStateId || !WorkspacePaths.SamePath(root, workspace.State.Root))
        {
            throw new InvalidOperationException("The selected Project changed. Reopen the Task before validating.");
        }

        var claim = await store.BeginUnitOfWorkAsync(location.ProjectStateId, project, location.Checkout, cancellationToken)
            .ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var task = claim.Data.Tasks.SingleOrDefault(item => item.Id == id)
            ?? throw new InvalidOperationException("The selected Task no longer exists.");
        var (context, branch) = await CaptureTaskTargetAsync(location, project, task, cancellationToken).ConfigureAwait(false);

        var layer1 = TaskCompletenessEvaluator.EvaluateDeterministic(task.Current);
        if (!layer1.IsComplete)
        {
            await RecordValidationAttemptAsync(claim, task, layer1, time.GetUtcNow(), null, cancellationToken).ConfigureAwait(false);
            return layer1;
        }

        var hasPriorValidationFailure = task.WorkflowRevisions?.Any(rev =>
            rev.DefinitionRevision == task.Current.Revision
            && rev.Stages.Any(stage => stage.Kind == TaskWorkflowStageKind.Validation
                && stage.Attempts.Any(attempt => attempt.State is TaskWorkflowAttemptState.Failed or TaskWorkflowAttemptState.NeedsInput)))
            == true;
        if (task.Current.Revision == 1 && !hasPriorValidationFailure && branch.Revision == task.Current.PlanningRevision)
        {
            var cached = new TaskValidationResult(true, "Reused validated Prepare completeness proof.", [],
                UsedAiReview: false, ReusedCachedProof: true);
            await RecordValidationAttemptAsync(claim, task, cached, time.GetUtcNow(), null, cancellationToken).ConfigureAwait(false);
            return cached;
        }

        var started = time.GetUtcNow();
        await workspace.ReloadScopeOverridesAsync(cancellationToken).ConfigureAwait(false);
        var outputLanguage = ResolveProjectOutputLanguage(project);
        var prompt = TaskValidationPromptBuilder.Build(task.Current, outputLanguage);
        var schema = AgentValidationJsonContext.Default.TaskValidationResponse.GetJsonSchemaAsNode(
            new JsonSchemaExporterOptions() { TreatNullObliviousAsNonNullable = true, });
        using var schemaDocument = JsonDocument.Parse(schema.ToJsonString());
        var roleAssignment = workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Validation)
            ?? workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Prepare);
        var result = await agents.AnalyzeAsync(context.WorkingDirectory, prompt, null, schemaDocument.RootElement.Clone(), null,
            cancellationToken, usesInteractiveSlot: false, roleAssignment: roleAssignment).ConfigureAwait(false);
        RequireCompletePlannerResult(result);
        var parsed = JsonSerializer.Deserialize(result.FinalResponse!, AgentValidationJsonContext.Default.TaskValidationResponse)
            ?? throw new InvalidDataException("The Validation agent returned no structured validation response.");

        var issues = parsed.Issues?.Where(item => item is not null && !string.IsNullOrWhiteSpace(item.Question)).ToArray()
            ?? Array.Empty<TaskConfirmationItem>();
        var validation = new TaskValidationResult(parsed.IsComplete && issues.Length == 0, parsed.Summary, issues, UsedAiReview: true);
        await RecordValidationAttemptAsync(claim, task, validation, started, result, cancellationToken).ConfigureAwait(false);
        return validation;
    }

    private ResolvedOutputLanguage ResolveProjectOutputLanguage(RepositoryIdentity project)
    {
        return workspace.ResolveEffectiveOutputLanguage(project, appearance?.State.ResolvedCulture);
    }

    private async Task RecordValidationAttemptAsync(
        ITaskUnitOfWork claim,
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
        var artifactRef = runResult?.RunId ?? runResult?.SessionId;
        var item = new TaskWorkflowEvidence(evidenceKind, summary, artifactRef, task.Current.PlanningRevision);
        var evidence = new List<TaskWorkflowEvidence>() { item, };

        var revisions = task.WorkflowRevisions?.ToList() ?? [];
        var revisionIndex = revisions.FindIndex(item => item.DefinitionRevision == task.Current.Revision);
        var currentRevision = revisionIndex >= 0 ? revisions[revisionIndex]
            : new TaskWorkflowRevision(revisions.Count + 1, task.Current.Revision, [], []);
        var stages = currentRevision.Stages.ToList();
        var stageIndex = stages.FindIndex(item => item.Kind == TaskWorkflowStageKind.Validation);
        var stage = stageIndex >= 0 ? stages[stageIndex]
            : new TaskWorkflowStage(1, "Task Completeness Validation", TaskWorkflowStageKind.Validation, []);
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
            runResult?.RunId);
        stage = stage with { Attempts = [.. stage.Attempts, attempt,], };
        if (stageIndex >= 0)
        {
            stages[stageIndex] = stage;
        }
        else
        {
            stages.Insert(0, stage);
        }

        currentRevision = currentRevision with { Stages = stages, };
        if (revisionIndex >= 0)
        {
            revisions[revisionIndex] = currentRevision;
        }
        else
        {
            revisions.Add(currentRevision);
        }

        var updatedTask = task with { WorkflowRevisions = revisions, };
        if (!validation.IsComplete && validation.Issues.Count > 0)
        {
            var nextDef = task.Current with
            {
                Revision = task.Current.Revision + 1,
                ConfirmationItems = validation.Issues,
            };
            updatedTask = updatedTask with { Revisions = [.. task.Revisions, nextDef,], QueueOrder = null, };
        }

        var updatedData = claim.Data with
        {
            Tasks = claim.Data.Tasks.Select(item => item.Id == task.Id ? updatedTask : item).ToArray(),
        };
        await claim.CommitAsync(updatedData, cancellationToken).ConfigureAwait(false);
    }

    private async Task ProcessPreparationQueueAsync()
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
                    results = await PrepareGroupedInWorkspaceAsync(next.Root, projectStateId, next.Project, next.Sources,
                        next.Queue, next.Granularity, next.Cancellation.Token).ConfigureAwait(false);
                }
                else
                {
                    results = await PrepareGroupedAsync(next.Project, next.Sources, next.Queue, next.Granularity,
                        next.Cancellation.Token).ConfigureAwait(false);
                }

                var primary = results.FirstOrDefault(item => item.Status is PreparationStatus.Failed or PreparationStatus.Interrupted)
                    ?? (results.Count > 0 ? results[0] : null);
                var totalTasks = results.Sum(item => item.TaskIds.Count);
                outcome = new(
                    next.RequestId,
                    next.ProjectName,
                    primary?.Status ?? PreparationStatus.Prepared,
                    totalTasks,
                    primary?.Diagnostic,
                    time.GetUtcNow());
                if (logger is not null)
                {
                    LogPrepareCompleted(logger, next.RequestId, next.ProjectName, outcome.Status, totalTasks,
                        outcome.Diagnostic ?? "none");
                }
            }
            catch (Exception exception) when (exception is OperationCanceledException or InvalidOperationException
                or InvalidDataException or JsonException or ArgumentException or IOException or UnauthorizedAccessException)
            {
                var status = exception is OperationCanceledException ? PreparationStatus.Interrupted : PreparationStatus.Failed;
                outcome = new(next.RequestId, next.ProjectName, status, 0, exception.Message, time.GetUtcNow());
                if (logger is not null)
                {
                    LogPrepareBackgroundEnded(logger, exception, next.RequestId, next.ProjectName, status, exception.Message);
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