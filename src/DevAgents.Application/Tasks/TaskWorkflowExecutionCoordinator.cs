// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowExecutionCoordinator.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Schema;

using DevAgents.Agents;
using DevAgents.Agents.Planning;
using DevAgents.Application.Activity;
using DevAgents.Application.Agents;
using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Projects;
using DevAgents.Application.Workspaces;

using Microsoft.Extensions.Logging;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Tasks;

[Singleton]
public sealed partial class TaskWorkflowExecutionCoordinator(
    WorkspaceService workspace,
    ITaskRepository store,
    AgentWorkflow agents,
    ITaskWorktreeManager worktrees,
    ITaskVerificationRunner verifier,
    TimeProvider time,
    IAppearanceService? appearance = null,
    ILogger<TaskWorkflowExecutionCoordinator>? logger = null,
    IAgentActivityService? activity = null) : IDisposable
{
    private const int MAX_SLICE_REWORK_ROUNDS = 2;

    private static readonly TimeSpan _defaultStallTimeout = TimeSpan.FromMinutes(3);

    private readonly ConcurrentDictionary<(Guid ProjectStateId, int TaskId), ActiveExecution> _active = [];

    private readonly ConcurrentDictionary<(Guid ProjectStateId, int TaskId), IReadOnlyList<string>> _sliceTargetFiles = [];

    public event EventHandler<TaskWorkflowChangedEventArgs>? WorkflowChanged;

    public delegate Task<TaskValidationResult> TaskValidationHandler(
        string root, Guid projectStateId, RepositoryIdentity project, int taskId, CancellationToken cancellationToken);

    public bool IsRunning(in Guid projectStateId, int taskId)
    {
        return _active.ContainsKey((projectStateId, taskId));
    }

    internal string? LastError { get; private set; }

#pragma warning disable RCS1231 // Async method cannot take an in parameter.
    public Task StartOrResumeAsync(
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        int taskId,
        TaskValidationHandler validateTask,
        CancellationToken cancellationToken)
#pragma warning restore RCS1231
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(validateTask);
        cancellationToken.ThrowIfCancellationRequested();

        var key = (projectStateId, taskId);
        if (_active.ContainsKey(key))
        {
            return Task.CompletedTask;
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entry = new ActiveExecution(completion.Task);
        if (!_active.TryAdd(key, entry))
        {
            entry.Dispose();
            return Task.CompletedTask;
        }

#pragma warning disable CA2025 // RunTaskLoopAsync owns disposing entry in its finally block.
        _ = RunTaskLoopAsync(key, root, projectStateId, project, taskId, validateTask, entry, completion);
#pragma warning restore CA2025
        return Task.CompletedTask;
    }

#pragma warning disable RCS1231 // Async method cannot take an in parameter.
    public async Task PauseAsync(Guid projectStateId, int taskId, CancellationToken cancellationToken)
#pragma warning restore RCS1231
    {
        var key = (projectStateId, taskId);
        if (!_active.TryGetValue(key, out var entry))
        {
            return;
        }

        await entry.Cancellation.CancelAsync().ConfigureAwait(false);
        await entry.Completion.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

#pragma warning disable RCS1231 // Async method cannot take an in parameter.
    public async Task CancelAsync(
        Guid projectStateId, string checkout, int taskId, CancellationToken cancellationToken)
#pragma warning restore RCS1231
    {
        var key = (projectStateId, taskId);
        if (_active.TryGetValue(key, out var entry))
        {
            await entry.Cancellation.CancelAsync().ConfigureAwait(false);
            await entry.Completion.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        await worktrees.RemoveWorktreeAsync(checkout, taskId, cancellationToken).ConfigureAwait(false);
    }

#pragma warning disable RCS1231 // Async method cannot take an in parameter.
    public async Task WaitForIdleAsync(Guid projectStateId, int taskId, CancellationToken cancellationToken)
#pragma warning restore RCS1231
    {
        if (!_active.TryGetValue((projectStateId, taskId), out var entry))
        {
            return;
        }

        await entry.Completion.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        foreach (var entry in _active.Values)
        {
            entry.Cancellation.Cancel();
            entry.Dispose();
        }

        _active.Clear();
    }

    private async Task RunTaskLoopAsync(
        (Guid ProjectStateId, int TaskId) key,
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        int taskId,
        TaskValidationHandler validateTask,
        ActiveExecution entry,
        TaskCompletionSource completion)
    {
        string? worktreePath = null;
        string? wipPatchPath = null;
        var cts = entry.Cancellation;
        try
        {
            var token = cts.Token;
            var location = ResolveProjectLocation(project);
            if (location is null || location.Value.ProjectStateId != projectStateId)
            {
                return;
            }

            var checkout = location.Value.Checkout;
            wipPatchPath = Path.Combine(checkout, ".devagents", "tasks", "runs", $"task-{taskId}-wip.patch");

            var initialData = await store.ReadAsync(projectStateId, project, checkout, token).ConfigureAwait(false);
            var task = initialData.Tasks.SingleOrDefault(item => item.Id == taskId);
            if (task?.IsArchived != false || task.LastControlAction is TaskControlAction.Pause or TaskControlAction.Cancel)
            {
                return;
            }

            // 1. Mandatory Validation Gate (0-token reuse when current DefinitionRevision is already validated).
            if (!HasPassedValidationForCurrentDefinition(task))
            {
                var validation = await validateTask(root, projectStateId, project, taskId, token).ConfigureAwait(false);
                if (!validation.IsComplete)
                {
                    RaiseWorkflowChanged(projectStateId, project, taskId, "Validation", validation.Summary);
                    return;
                }

                initialData = await store.ReadAsync(projectStateId, project, checkout, token).ConfigureAwait(false);
                task = initialData.Tasks.SingleOrDefault(item => item.Id == taskId);
                if (task?.IsArchived != false || task.LastControlAction is TaskControlAction.Pause or TaskControlAction.Cancel)
                {
                    return;
                }
            }

            // 2. Allocate or reuse isolated Git worktree.
            var targetRevision = string.IsNullOrWhiteSpace(task.Current.PlanningRevision)
                || task.Current.PlanningRevision == "manual-draft"
                ? task.Current.TargetBranch
                : task.Current.PlanningRevision;
            var inferredProfile = TaskWorkflowProfileClassifier.InferDefault(task.Current);
            var worktree = await worktrees.EnsureWorktreeAsync(
                checkout, taskId, task.Current.TargetBranch, targetRevision,
                readOnly: inferredProfile == TaskWorkflowProfile.Investigation, token).ConfigureAwait(false);
            worktreePath = worktree.WorktreePath;

            // 3. Ensure active TaskWorkflowRevision matches current DefinitionRevision (rollover if edited while paused).
            var workflow = await EnsureActiveWorkflowRevisionAsync(
                projectStateId, project, checkout, task, inferredProfile, token).ConfigureAwait(false);

            var contextMap = BuildContextMap(project, task.Current.TargetBranch, worktree.BaseCommitSha);
            var outputLanguage = workspace.ResolveEffectiveOutputLanguage(project, appearance?.State.ResolvedCulture);

            // 4. Planning Stage (single structured turn, skipped if already Passed in current workflow revision).
            var planningStage = workflow.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Planning);
            if (planningStage is not null && !IsStagePassed(planningStage))
            {
                workflow = await ExecutePlanningStageAsync(
                    location.Value.WorkspaceId, projectStateId, project, checkout, worktree.WorktreePath,
                    worktree.BaseCommitSha, task, workflow, planningStage, contextMap, outputLanguage, token)
                    .ConfigureAwait(false);
            }

            var profile = workflow.Profile ?? inferredProfile;
            var setup = ResolveSetupObservation(project);
            var reworkRound = 0;
            string? pendingFailureDigest = null;

            while (true)
            {
                token.ThrowIfCancellationRequested();

                // 5. Execute slices in order, skipping already-Passed slices.
                var passedSummaries = new List<string>();
                foreach (var slice in workflow.Slices)
                {
                    token.ThrowIfCancellationRequested();
                    var implStage = slice.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Implementation)
                        ?? (slice.Stages.Count > 0 ? slice.Stages[0] : null);
                    if (implStage is null)
                    {
                        continue;
                    }

                    if (IsStagePassed(implStage))
                    {
                        var passedSummary = implStage.Attempts.Count > 0
                            ? implStage.Attempts[^1].Summary ?? "Completed."
                            : "Completed.";
                        passedSummaries.Add($"Slice #{slice.Id} ({slice.Title}): {passedSummary}");
                        continue;
                    }

                    var targetFiles = _sliceTargetFiles.TryGetValue((projectStateId, slice.Id), out var mappedFiles)
                        ? mappedFiles
                        : ExtractScopePaths(task.Current.Scope);
                    var wipSummary = await ReadWipSummaryIfExistsAsync(wipPatchPath, token).ConfigureAwait(false);

                    var (updatedWorkflow, sliceSucceeded, sliceSummary) = await ExecuteDocumentationSliceAsync(
                        location.Value.WorkspaceId, projectStateId, project, checkout, worktree.WorktreePath,
                        worktree.BaseCommitSha, task, workflow, slice, implStage, targetFiles, contextMap,
                        outputLanguage, passedSummaries, pendingFailureDigest, wipSummary, wipPatchPath, profile, token)
                        .ConfigureAwait(false);
                    workflow = updatedWorkflow;
                    pendingFailureDigest = null;

                    if (!sliceSucceeded)
                    {
                        return;
                    }

                    passedSummaries.Add($"Slice #{slice.Id} ({slice.Title}): {sliceSummary}");
                }

                // 6. Deterministic Verification Stage (Harness, 0 AI tokens).
                var verificationStage = workflow.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Verification);
                if (verificationStage is null || IsStagePassed(verificationStage))
                {
                    return;
                }

                var candidateSha = await ResolveHeadShaAsync(worktree.WorktreePath, worktree.BaseCommitSha, token)
                    .ConfigureAwait(false);
                var verifyRequest = new TaskVerificationRequest(
                    projectStateId,
                    worktree.WorktreePath,
                    worktree.BaseCommitSha,
                    candidateSha,
                    profile,
                    ExtractScopePaths(task.Current.Scope),
                    setup?.Configuration.VerificationScript,
                    setup?.VerificationScriptBlobSha,
                    RunScript: profile != TaskWorkflowProfile.Documentation
                        || (setup?.VerificationScriptPresent == true
                            && !string.IsNullOrWhiteSpace(setup.Configuration.VerificationScript)));

                var (afterVerifyWorkflow, verifyOutcome) = await ExecuteVerificationStageAsync(
                    projectStateId, project, checkout, taskId, workflow, verificationStage, verifyRequest, token)
                    .ConfigureAwait(false);
                workflow = afterVerifyWorkflow;

                if (verifyOutcome.Passed)
                {
                    await PublishActivityAsync(
                        projectStateId, project, task, AgentActivityRole.Coordinator,
                        AgentActivityEventKind.TaskCompleted, AgentActivityAttention.Informational,
                        verificationStage.Title, token).ConfigureAwait(false);
                    return;
                }

                reworkRound++;
                if (reworkRound > MAX_SLICE_REWORK_ROUNDS || workflow.Slices.Count == 0)
                {
                    return;
                }

                // Route verification failure back into the last slice for bounded rework.
                pendingFailureDigest = verifyOutcome.FailureDigest ?? verifyOutcome.Summary;
                workflow = await ReopenLastSliceForReworkAsync(
                    projectStateId, project, checkout, taskId, workflow, pendingFailureDigest, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            await SettleInterruptedAsync(projectStateId, project, taskId, worktreePath, wipPatchPath).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            LastError = $"{exception.GetType().Name}: {exception.Message}";
            if (logger is not null)
            {
                LogWorkflowExecutionFailed(logger, exception, taskId, exception.Message);
            }

            await SettleFailedAsync(projectStateId, project, taskId, exception.Message).ConfigureAwait(false);
        }
        finally
        {
            _active.TryRemove(key, out _);
            entry.Dispose();
            completion.TrySetResult();
        }
    }

    private async Task<TaskWorkflowRevision> EnsureActiveWorkflowRevisionAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        PreparedTask task,
        TaskWorkflowProfile defaultProfile,
        CancellationToken cancellationToken)
    {
        var existing = task.WorkflowRevisions?.LastOrDefault(rev => rev.DefinitionRevision == task.Current.Revision);
        if (existing?.Stages.Any(stage => stage.Kind == TaskWorkflowStageKind.Planning) == true)
        {
            return existing;
        }

        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var current = claim.Data.Tasks.Single(item => item.Id == task.Id);
        var latest = current.WorkflowRevisions?.LastOrDefault(rev => rev.DefinitionRevision == current.Current.Revision);
        if (latest is not null)
        {
            if (latest.Stages.Any(stage => stage.Kind == TaskWorkflowStageKind.Planning))
            {
                return latest;
            }

            var nextStageId = latest.Stages.Concat(latest.Slices.SelectMany(slice => slice.Stages))
                .Select(stage => stage.Id)
                .DefaultIfEmpty(0)
                .Max() + 1;
            var appendedPlanning = new TaskWorkflowStage(nextStageId, "Planning", TaskWorkflowStageKind.Planning, []);
            var updatedLatest = latest with
            {
                Profile = latest.Profile ?? defaultProfile,
                Stages = [.. latest.Stages, appendedPlanning,],
            };
            await CommitTaskAsync(claim, ReplaceWorkflowRevision(current, updatedLatest), cancellationToken)
                .ConfigureAwait(false);
            RaiseWorkflowChanged(projectStateId, project, task.Id, appendedPlanning.Title);
            return updatedLatest;
        }

        var nextRevisionNumber = (current.WorkflowRevisions?.Count ?? 0) + 1;
        var planningStage = new TaskWorkflowStage(1, "Planning", TaskWorkflowStageKind.Planning, []);
        var created = new TaskWorkflowRevision(nextRevisionNumber, current.Current.Revision, [planningStage,], [], defaultProfile);
        var updatedTask = current with { WorkflowRevisions = [.. current.WorkflowRevisions ?? [], created,], };
        await CommitTaskAsync(claim, updatedTask, cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, task.Id, planningStage.Title);
        return created;
    }

    private async Task<TaskWorkflowRevision> ExecutePlanningStageAsync(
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
        CancellationToken cancellationToken)
    {
        var startedAt = time.GetUtcNow();
        workflow = await AppendAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, planningStage.Id,
            new TaskWorkflowAttempt(
                planningStage.Attempts.Count + 1,
                TaskWorkflowAttemptState.Running,
                TaskWorkflowActor.Agent,
                startedAt,
                null,
                baseCommitSha,
                "Planning workflow slices.",
                []),
            cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, task.Id, planningStage.Title, "Planning slices...");

        var prompt = TaskWorkflowPlanningPromptBuilder.Build(
            task.Current, contextMap, outputLanguage, workflow.Profile ?? TaskWorkflowProfileClassifier.InferDefault(task.Current));
        var schema = AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload.GetJsonSchemaAsNode(
            new JsonSchemaExporterOptions() { TreatNullObliviousAsNonNullable = true, });
        using var schemaDoc = JsonDocument.Parse(schema.ToJsonString());

        var roleAssignment = workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Planning)
            ?? workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Prepare)
            ?? workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Developer);
        var permit = new DispatchPermit(
            workspaceId, projectStateId, project, task.Id, task.Current.Revision, task.Current.TargetBranch,
            worktreePath, AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode, readOnlyFrame: true,
            time.GetUtcNow());

        var progress = new Progress<AgentRunEvent>(evt =>
        {
            if (string.IsNullOrWhiteSpace(evt.Text))
            {
                return;
            }

            RaiseWorkflowChanged(projectStateId, project, task.Id, planningStage.Title, evt.Text);
        });

        var result = await agents.ExecuteStageAsync(
            permit, prompt, progress, schemaDoc.RootElement.Clone(), null, roleAssignment, cancellationToken,
            stallTimeout: _defaultStallTimeout).ConfigureAwait(false);

        if (result.Status == AgentRunStatus.Canceled || cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (result.Status != AgentRunStatus.Completed || string.IsNullOrWhiteSpace(result.FinalResponse))
        {
            var reason = result.Diagnostic ?? $"Planning failed with status {result.Status}.";
            _ = await CompleteAttemptAsync(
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
            var stageTitle = sliceProfile == TaskWorkflowProfile.Documentation
                ? $"Author · {slicePlan.Title}"
                : $"Implement · {slicePlan.Title}";
            var implStage = new TaskWorkflowStage(nextStageId++, stageTitle, TaskWorkflowStageKind.Implementation, []);
            slices.Add(new TaskImplementationSlice(
                sliceId, slicePlan.Title, slicePlan.Objective, criterionIds, [implStage,], sliceProfile));
            if (slicePlan.TargetFiles is { Count: > 0, })
            {
                _sliceTargetFiles[(projectStateId, sliceId)] = slicePlan.TargetFiles;
            }
            else if (plan.TargetFiles is { Count: > 0, })
            {
                _sliceTargetFiles[(projectStateId, sliceId)] = plan.TargetFiles;
            }
        }

        var verificationStage = new TaskWorkflowStage(nextStageId, "Verification", TaskWorkflowStageKind.Verification, []);
        var planSummary = string.IsNullOrWhiteSpace(plan.Rationale)
            ? $"Planned {slices.Count} slice(s) under {resolvedProfile} profile."
            : plan.Rationale;

        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var currentTask = claim.Data.Tasks.Single(item => item.Id == task.Id);
        var targetRev = currentTask.WorkflowRevisions!.Single(rev => rev.Revision == workflow.Revision);
        var updatedPlanning = FinishLastAttempt(
            targetRev.Stages.Single(s => s.Id == planningStage.Id),
            TaskWorkflowAttemptState.Passed,
            planSummary,
            [new(TaskWorkflowEvidenceKind.Assessed, planSummary, result.RunId ?? result.SessionId, baseCommitSha),],
            result,
            baseCommitSha,
            time.GetUtcNow());

        var remainingStages = targetRev.Stages
            .Where(s => s.Id != planningStage.Id && s.Kind != TaskWorkflowStageKind.Verification);
        var updatedRevision = targetRev with
        {
            Profile = resolvedProfile,
            Stages = [.. remainingStages, updatedPlanning, verificationStage,],
            Slices = slices,
        };
        var updatedTask = ReplaceWorkflowRevision(currentTask, updatedRevision);
        await CommitTaskAsync(claim, updatedTask, cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, task.Id, planningStage.Title, planSummary);
        return updatedRevision;
    }

    private async Task<(TaskWorkflowRevision Workflow, bool Succeeded, string Summary)> ExecuteDocumentationSliceAsync(
        Guid workspaceId,
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        string worktreePath,
        string baseCommitSha,
        PreparedTask task,
        TaskWorkflowRevision workflow,
        TaskImplementationSlice slice,
        TaskWorkflowStage stage,
        IReadOnlyList<string> targetFiles,
        string contextMap,
        ResolvedOutputLanguage outputLanguage,
        IReadOnlyList<string> passedSummaries,
        string? failureDigest,
        string? wipPatchSummary,
        string wipPatchPath,
        TaskWorkflowProfile profile,
        CancellationToken cancellationToken)
    {
        var startedAt = time.GetUtcNow();
        workflow = await AppendAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, stage.Id,
            new TaskWorkflowAttempt(
                stage.Attempts.Count + 1,
                TaskWorkflowAttemptState.Running,
                TaskWorkflowActor.Agent,
                startedAt,
                null,
                baseCommitSha,
                $"Executing {slice.Title}.",
                []),
            cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, task.Id, stage.Title, $"Working on {slice.Title}...");

        var prompt = DocumentationSlicePromptBuilder.Build(
            task.Current, slice, targetFiles, contextMap, outputLanguage, passedSummaries, failureDigest, wipPatchSummary);
        var roleAssignment = workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Developer);
        var permit = new DispatchPermit(
            workspaceId, projectStateId, project, task.Id, task.Current.Revision, task.Current.TargetBranch,
            worktreePath,
            AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode | AgentEffect.WriteWorktreeCode,
            readOnlyFrame: false,
            time.GetUtcNow());

        var progress = new Progress<AgentRunEvent>(evt =>
        {
            if (string.IsNullOrWhiteSpace(evt.Text))
            {
                return;
            }

            RaiseWorkflowChanged(projectStateId, project, task.Id, stage.Title, evt.Text);
        });

        var result = await agents.ExecuteStageAsync(
            permit, prompt, progress, null, null, roleAssignment, cancellationToken,
            stallTimeout: _defaultStallTimeout).ConfigureAwait(false);

        if (result.Status == AgentRunStatus.Canceled || cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (result.Status != AgentRunStatus.Completed)
        {
            var failure = result.Diagnostic ?? $"Slice execution ended with {result.Status}.";
            workflow = await CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, stage.Id,
                TaskWorkflowAttemptState.Failed, failure,
                [new(TaskWorkflowEvidenceKind.Assessed, failure, result.RunId ?? result.SessionId, baseCommitSha),],
                result, baseCommitSha, cancellationToken).ConfigureAwait(false);
            RaiseWorkflowChanged(projectStateId, project, task.Id, stage.Title, failure);
            return (workflow, false, failure);
        }

        var commit = await worktrees.CommitCheckpointAsync(
            worktreePath,
            string.Create(CultureInfo.InvariantCulture, $"docs(task-&{task.Id}): {slice.Title}"),
            targetFiles,
            documentationOnly: profile == TaskWorkflowProfile.Documentation,
            cancellationToken).ConfigureAwait(false);

        if (commit.FrameViolation is not null)
        {
            workflow = await CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, stage.Id,
                TaskWorkflowAttemptState.Failed, commit.FrameViolation,
                [new(TaskWorkflowEvidenceKind.Verified, commit.FrameViolation, $"frame-{task.Id}", baseCommitSha),],
                result, baseCommitSha, cancellationToken).ConfigureAwait(false);
            RaiseWorkflowChanged(projectStateId, project, task.Id, stage.Title, commit.FrameViolation);
            return (workflow, false, commit.FrameViolation);
        }

        if (File.Exists(wipPatchPath))
        {
            try
            {
                File.Delete(wipPatchPath);
            }
            catch (IOException)
            {
                // Best-effort cleanup of consumed WIP patch.
            }
        }

        var summary = string.IsNullOrWhiteSpace(result.FinalResponse)
            ? $"Updated {commit.ChangedFiles.Count} file(s)."
            : result.FinalResponse.Trim();
        var artifactRef = commit.HasChanges ? commit.CommitSha : (result.RunId ?? $"no-changes-{baseCommitSha}");
        var checkpointSummary = $"Checkpoint {ShortSha(commit.CommitSha)} ({commit.ChangedFiles.Count} file(s)).";
        workflow = await CompleteAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, stage.Id,
            TaskWorkflowAttemptState.Passed, summary,
            [new(TaskWorkflowEvidenceKind.Verified, checkpointSummary, artifactRef, commit.CommitSha),],
            result, commit.CommitSha, cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, task.Id, stage.Title, summary);
        return (workflow, true, summary);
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
        var startedAt = time.GetUtcNow();
        workflow = await AppendAttemptAsync(
            projectStateId, project, checkout, taskId, workflow.Revision, verificationStage.Id,
            new TaskWorkflowAttempt(
                verificationStage.Attempts.Count + 1,
                TaskWorkflowAttemptState.Running,
                TaskWorkflowActor.Harness,
                startedAt,
                null,
                request.CandidateCommitSha,
                "Running deterministic verification.",
                []),
            cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, taskId, verificationStage.Title, "Verifying candidate...");

        var outcome = await verifier.VerifyAsync(request, cancellationToken).ConfigureAwait(false);
        var state = outcome.Passed ? TaskWorkflowAttemptState.Passed : TaskWorkflowAttemptState.Failed;
        var summary = outcome.Passed ? outcome.Summary : (outcome.FailureDigest ?? outcome.Summary);
        workflow = await CompleteAttemptAsync(
            projectStateId, project, checkout, taskId, workflow.Revision, verificationStage.Id,
            state, summary,
            [new(TaskWorkflowEvidenceKind.Verified, outcome.Summary, outcome.ArtifactReference, request.CandidateCommitSha),],
            null, request.CandidateCommitSha, cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, taskId, verificationStage.Title, outcome.Summary);
        return (workflow, outcome);
    }

    private async Task<TaskWorkflowRevision> ReopenLastSliceForReworkAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        TaskWorkflowRevision workflow,
        string failureDigest,
        CancellationToken cancellationToken)
    {
        var targetSlice = workflow.Slices[^1];
        var targetStage = targetSlice.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Implementation)
            ?? targetSlice.Stages[^1];

        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var currentTask = claim.Data.Tasks.Single(item => item.Id == taskId);
        var rev = currentTask.WorkflowRevisions!.Single(item => item.Revision == workflow.Revision);
        var now = time.GetUtcNow();
        var reopenedAttempt = new TaskWorkflowAttempt(
            targetStage.Attempts.Count + 1,
            TaskWorkflowAttemptState.Failed,
            TaskWorkflowActor.Harness,
            now,
            now,
            null,
            failureDigest,
            []);
        var updatedStage = targetStage with { Attempts = [.. targetStage.Attempts, reopenedAttempt,], };
        var updatedSlice = targetSlice with
        {
            Stages = targetSlice.Stages.Select(s => s.Id == targetStage.Id ? updatedStage : s).ToArray(),
        };
        var updatedRev = rev with
        {
            Slices = rev.Slices.Select(s => s.Id == targetSlice.Id ? updatedSlice : s).ToArray(),
        };
        await CommitTaskAsync(claim, ReplaceWorkflowRevision(currentTask, updatedRev), cancellationToken).ConfigureAwait(false);
        return updatedRev;
    }

    private async Task<TaskWorkflowRevision> AppendAttemptAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        int workflowRevision,
        int stageId,
        TaskWorkflowAttempt attempt,
        CancellationToken cancellationToken)
    {
        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var currentTask = claim.Data.Tasks.Single(item => item.Id == taskId);
        var rev = currentTask.WorkflowRevisions!.Single(item => item.Revision == workflowRevision);
        var updated = UpdateStageInRevision(rev, stageId, stage => stage with { Attempts = [.. stage.Attempts, attempt,], });
        await CommitTaskAsync(claim, ReplaceWorkflowRevision(currentTask, updated), cancellationToken).ConfigureAwait(false);
        return updated;
    }

    private async Task<TaskWorkflowRevision> CompleteAttemptAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        int workflowRevision,
        int stageId,
        TaskWorkflowAttemptState state,
        string summary,
        IReadOnlyList<TaskWorkflowEvidence> evidence,
        AgentRunResult? runResult,
        string? candidateRevision,
        CancellationToken cancellationToken)
    {
        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var currentTask = claim.Data.Tasks.Single(item => item.Id == taskId);
        var rev = currentTask.WorkflowRevisions!.Single(item => item.Revision == workflowRevision);
        var now = time.GetUtcNow();
        var updated = UpdateStageInRevision(
            rev,
            stageId,
            stage => FinishLastAttempt(stage, state, summary, evidence, runResult, candidateRevision, now));
        await CommitTaskAsync(claim, ReplaceWorkflowRevision(currentTask, updated), cancellationToken).ConfigureAwait(false);
        return updated;
    }

    private async Task SettleInterruptedAsync(
        Guid projectStateId, RepositoryIdentity project, int taskId, string? worktreePath, string? wipPatchPath)
    {
        if (!string.IsNullOrWhiteSpace(worktreePath) && !string.IsNullOrWhiteSpace(wipPatchPath))
        {
            try
            {
                _ = await worktrees.ExportWipPatchAndResetAsync(worktreePath, wipPatchPath, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (logger is not null)
                {
                    LogWipExportFailed(logger, ex, taskId);
                }
            }
        }

        await SettleRunningAttemptAsync(projectStateId, project, taskId, TaskWorkflowAttemptState.Interrupted, "Paused by owner.")
            .ConfigureAwait(false);
    }

    private async Task SettleFailedAsync(Guid projectStateId, RepositoryIdentity project, int taskId, string reason)
    {
        await SettleRunningAttemptAsync(projectStateId, project, taskId, TaskWorkflowAttemptState.Failed, reason)
            .ConfigureAwait(false);
    }

    private async Task SettleRunningAttemptAsync(
        Guid projectStateId, RepositoryIdentity project, int taskId, TaskWorkflowAttemptState terminalState, string summary)
    {
        var location = ResolveProjectLocation(project);
        if (location is null || location.Value.ProjectStateId != projectStateId)
        {
            return;
        }

        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, location.Value.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var task = claim.Data.Tasks.SingleOrDefault(item => item.Id == taskId);
        if (task?.WorkflowRevisions is not { Count: > 0, })
        {
            return;
        }

        var latest = task.WorkflowRevisions[^1];
        var now = time.GetUtcNow();
        var changed = false;

        TaskWorkflowStage SettleStage(TaskWorkflowStage stage)
        {
            if (stage.Attempts.Count == 0 || stage.Attempts[^1].State != TaskWorkflowAttemptState.Running)
            {
                return stage;
            }

            changed = true;
            return FinishLastAttempt(stage, terminalState, summary, [], null, stage.Attempts[^1].CandidateRevision, now);
        }

        var updatedRevision = latest with
        {
            Stages = latest.Stages.Select(SettleStage).ToArray(),
            Slices = latest.Slices.Select(slice => slice with { Stages = slice.Stages.Select(SettleStage).ToArray(), }).ToArray(),
        };
        if (!changed)
        {
            return;
        }

        await CommitTaskAsync(claim, ReplaceWorkflowRevision(task, updatedRevision), CancellationToken.None).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, taskId, message: summary);
    }

    private static TaskWorkflowStage FinishLastAttempt(
        TaskWorkflowStage stage,
        TaskWorkflowAttemptState state,
        string summary,
        IReadOnlyList<TaskWorkflowEvidence> evidence,
        AgentRunResult? runResult,
        string? candidateRevision,
        in DateTimeOffset finishedAt)
    {
        if (stage.Attempts.Count == 0)
        {
            return stage;
        }

        var last = stage.Attempts[^1];
        var settled = last with
        {
            State = state,
            FinishedAt = finishedAt < last.StartedAt ? last.StartedAt : finishedAt,
            CandidateRevision = candidateRevision ?? last.CandidateRevision,
            Summary = summary,
            Evidence = evidence.Count > 0 ? evidence : last.Evidence,
            Runtime = runResult?.Runtime ?? last.Runtime,
            ModelId = runResult?.ModelId ?? last.ModelId,
            SessionId = runResult?.SessionId ?? last.SessionId,
            RunId = runResult?.RunId ?? last.RunId,
        };
        return stage with { Attempts = [.. stage.Attempts.Take(stage.Attempts.Count - 1), settled,], };
    }

    private static TaskWorkflowRevision UpdateStageInRevision(
        TaskWorkflowRevision revision, int stageId, Func<TaskWorkflowStage, TaskWorkflowStage> update)
    {
        return revision with
        {
            Stages = revision.Stages.Select(stage => stage.Id == stageId ? update(stage) : stage).ToArray(),
            Slices = revision.Slices.Select(slice => slice with
            {
                Stages = slice.Stages.Select(stage => stage.Id == stageId ? update(stage) : stage).ToArray(),
            }).ToArray(),
        };
    }

    private static PreparedTask ReplaceWorkflowRevision(PreparedTask task, TaskWorkflowRevision updated)
    {
        var list = (task.WorkflowRevisions ?? []).Select(item => item.Revision == updated.Revision ? updated : item).ToArray();
        return task with { WorkflowRevisions = list, };
    }

    private static async Task CommitTaskAsync(
        ITaskUnitOfWork claim, PreparedTask updatedTask, CancellationToken cancellationToken)
    {
        var updatedData = claim.Data with
        {
            Tasks = claim.Data.Tasks.Select(item => item.Id == updatedTask.Id ? updatedTask : item).ToArray(),
        };
        await claim.CommitAsync(updatedData, cancellationToken).ConfigureAwait(false);
    }

    private static bool HasPassedValidationForCurrentDefinition(PreparedTask task)
    {
        return task.WorkflowRevisions?.Any(rev =>
            rev.DefinitionRevision == task.Current.Revision
            && rev.Stages.Any(stage =>
                stage.Kind == TaskWorkflowStageKind.Validation
                && stage.Attempts.Any(attempt => attempt.State == TaskWorkflowAttemptState.Passed))) == true;
    }

    private static bool IsStagePassed(TaskWorkflowStage stage)
    {
        return stage.Attempts.Count > 0 && stage.Attempts[^1].State == TaskWorkflowAttemptState.Passed;
    }

    private static string[] ExtractScopePaths(IReadOnlyList<string> scope)
    {
        return scope
            .Where(item => !string.IsNullOrWhiteSpace(item)
                && (item.Contains('/', StringComparison.Ordinal) || item.Contains('\\', StringComparison.Ordinal)
                    || item.Contains('.', StringComparison.Ordinal)))
            .Select(item => item.Trim().Trim('`'))
            .ToArray();
    }

    private static async Task<string?> ReadWipSummaryIfExistsAsync(string wipPatchPath, CancellationToken cancellationToken)
    {
        if (!File.Exists(wipPatchPath))
        {
            return null;
        }

        var text = await File.ReadAllTextAsync(wipPatchPath, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var preview = string.Join('\n', lines.Take(60));
        return lines.Length > 60 ? $"{preview}\n... ({lines.Length - 60} more lines)" : preview;
    }

    private static async Task<string> ResolveHeadShaAsync(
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

    private ProjectSetupObservation? ResolveSetupObservation(RepositoryIdentity project)
    {
        return workspace.State.Projects
            .FirstOrDefault(item => item.Registration.Identity == project)?.Setup;
    }

    private string BuildContextMap(RepositoryIdentity project, string branch, string revision)
    {
        var setup = ResolveSetupObservation(project);
        if (setup is not null)
        {
            return ProjectContextMapBuilder.BuildPromptContext(setup, ProjectContextRole.Planner, hasReadTools: true);
        }

        var shortSha = revision.Length > 10 ? revision[..10] : revision;
        return $"## Repository Context Map\n\nBranch: `{branch}` (`{shortSha}`) · Verification script: not configured";
    }

    private (Guid WorkspaceId, Guid ProjectStateId, string Checkout)? ResolveProjectLocation(RepositoryIdentity project)
    {
        var state = workspace.State;
        if (string.IsNullOrWhiteSpace(state.Root))
        {
            return null;
        }

        var entry = state.Projects.FirstOrDefault(item => item.Registration.Identity == project);
        if (entry is null)
        {
            return null;
        }

        var workspaceId = state.Manifest?.WorkspaceId ?? entry.Registration.ProjectStateId;
        return (workspaceId, entry.Registration.ProjectStateId, WorkspacePaths.Resolve(state.Root, entry.Registration.CheckoutPath));
    }

    private void RaiseWorkflowChanged(
        in Guid projectStateId, RepositoryIdentity project, int taskId, string? stageTitle = null, string? message = null)
    {
        WorkflowChanged?.Invoke(this, new(projectStateId, project, taskId, stageTitle, message));
    }

    private async Task PublishActivityAsync(
        Guid projectStateId, RepositoryIdentity project, PreparedTask task, AgentActivityRole role,
        AgentActivityEventKind eventKind, AgentActivityAttention attention, string? detail, CancellationToken cancellationToken)
    {
        if (activity is null)
        {
            return;
        }

        var target = AgentActivityPublisher.CreateTarget(workspace.State, project, projectStateId, ProjectObjectKind.Task, task.Id);
        await AgentActivityPublisher.TryPublishAsync(
            activity, role, eventKind, attention, target, time,
            subjectTitle: task.Current.Title, detail: detail, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static string ShortSha(string sha)
    {
        return sha.Length > 8 ? sha[..8] : sha;
    }

    private sealed class ActiveExecution(Task completion) : IDisposable
    {
        public CancellationTokenSource Cancellation { get; } = new();

        public Task Completion { get; } = completion;

        public void Dispose()
        {
            Cancellation.Dispose();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Task &{TaskId} workflow execution failed: {Message}")]
    private static partial void LogWorkflowExecutionFailed(ILogger logger, Exception exception, int taskId, string message);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to export WIP patch for interrupted Task &{TaskId}.")]
    private static partial void LogWipExportFailed(ILogger logger, Exception exception, int taskId);
}