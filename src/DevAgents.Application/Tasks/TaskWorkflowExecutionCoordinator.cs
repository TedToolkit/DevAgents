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
using System.Threading.Channels;

using DevAgents.Agents;
using DevAgents.Agents.Planning;
using DevAgents.Agents.Review;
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
    IAgentActivityService? activity = null,
    ITaskDeliveryPublisher? deliveryPublisher = null) : IDisposable
{
    private const int MAX_SLICE_REWORK_ROUNDS = 2;

    private const int MAX_REPLAN_ROUNDS = 2;

    private const int MAX_REVIEW_ROUNDS = 3;

    private const int MAX_REVIEW_DIFF_CHARS = 24_000;

    private const int DISPATCH_WORKER_COUNT = 2;

    private static readonly TimeSpan _defaultStallTimeout = TimeSpan.FromMinutes(3);

    private static readonly TimeSpan _liveProgressThrottle = TimeSpan.FromMilliseconds(300);

    private readonly ConcurrentDictionary<(Guid ProjectStateId, int TaskId), ActiveExecution> _active = [];

    private readonly ConcurrentDictionary<(Guid ProjectStateId, int TaskId, int SliceId), IReadOnlyList<string>> _sliceTargetFiles = [];

    private readonly ConcurrentDictionary<(Guid ProjectStateId, string Checkout), byte> _reconciledProjects = [];

    private readonly Channel<WorkflowDispatchItem> _dispatchChannel = Channel.CreateUnbounded<WorkflowDispatchItem>(
        new UnboundedChannelOptions() { SingleReader = false, SingleWriter = false, });

    private readonly Lock _workerLock = new();

    private Task[]? _workers;

    private bool _disposed;

    public event EventHandler<TaskWorkflowChangedEventArgs>? WorkflowChanged;

    public delegate Task<TaskValidationResult> TaskValidationHandler(
        string root, Guid projectStateId, RepositoryIdentity project, int taskId, CancellationToken cancellationToken);

    internal string? LastError { get; private set; }

    public void NotifyWorkflowChanged(
        in Guid projectStateId, RepositoryIdentity project, int taskId, string? stageTitle = null, string? message = null,
        TaskWorkflowChangeKind kind = TaskWorkflowChangeKind.StateChanged)
    {
        RaiseWorkflowChanged(projectStateId, project, taskId, stageTitle, message, kind);
    }

    public bool IsRunning(in Guid projectStateId, int taskId)
    {
        return _active.ContainsKey((projectStateId, taskId));
    }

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

        lock (_workerLock)
        {
            if (_disposed)
            {
                _active.TryRemove(key, out _);
                entry.Dispose();
                return Task.CompletedTask;
            }

            EnsureWorkersStartedLocked();
        }

        if (!_dispatchChannel.Writer.TryWrite(
            new WorkflowDispatchItem(key, root, projectStateId, project, taskId, validateTask, entry, completion)))
        {
            _active.TryRemove(key, out _);
            entry.Dispose();
        }

        return Task.CompletedTask;
    }

#pragma warning disable RCS1231 // Async method cannot take an in parameter.
    public async Task ReconcileOrphanedRunsAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        CancellationToken cancellationToken)
#pragma warning restore RCS1231
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);
        if (!_reconciledProjects.TryAdd((projectStateId, checkout), 0))
        {
            return;
        }

        var snapshot = await store.ReadAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        var hasOrphan = snapshot.Tasks.Any(task =>
            !task.IsArchived
            && !_active.ContainsKey((projectStateId, task.Id))
            && HasRunningAttempt(task));
        if (!hasOrphan)
        {
            return;
        }

        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var now = time.GetUtcNow();
        var reconciledTaskIds = new List<int>();
        var updatedTasks = claim.Data.Tasks.Select(task =>
        {
            if (task.IsArchived || _active.ContainsKey((projectStateId, task.Id)) || !HasRunningAttempt(task))
            {
                return task;
            }

            var settled = SettleOrphanedTask(task, now);
            reconciledTaskIds.Add(task.Id);
            return settled;
        }).ToArray();

        if (reconciledTaskIds.Count == 0)
        {
            return;
        }

        await claim.CommitAsync(claim.Data with { Tasks = updatedTasks, }, cancellationToken).ConfigureAwait(false);
        foreach (var taskId in reconciledTaskIds)
        {
            RaiseWorkflowChanged(projectStateId, project, taskId, message: "Recovered interrupted workflow run.");
        }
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
        Guid projectStateId, string checkout, int taskId, string? branchName, CancellationToken cancellationToken)
#pragma warning restore RCS1231
    {
        var key = (projectStateId, taskId);
        if (_active.TryGetValue(key, out var entry))
        {
            await entry.Cancellation.CancelAsync().ConfigureAwait(false);
            await entry.Completion.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        await worktrees.RemoveWorktreeAsync(checkout, taskId, branchName, cancellationToken).ConfigureAwait(false);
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
        lock (_workerLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _dispatchChannel.Writer.TryComplete();
        }

        foreach (var entry in _active.Values)
        {
            entry.Cancellation.Cancel();
            entry.Dispose();
        }

        _active.Clear();
    }

    private void EnsureWorkersStartedLocked()
    {
        if (_workers is not null)
        {
            return;
        }

        _workers = Enumerable.Range(0, DISPATCH_WORKER_COUNT)
            .Select(_ => Task.Run(ProcessDispatchQueueAsync))
            .ToArray();
    }

    private async Task ProcessDispatchQueueAsync()
    {
        await foreach (var item in _dispatchChannel.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            await RunTaskLoopAsync(
                item.Key,
                item.Root,
                item.ProjectStateId,
                item.Project,
                item.TaskId,
                item.ValidateTask,
                item.Entry,
                item.Completion).ConfigureAwait(false);
        }
    }

    private static bool HasRunningAttempt(PreparedTask task)
    {
        return task.WorkflowRevisions?.Any(rev =>
            rev.Stages.Concat(rev.Slices.SelectMany(slice => slice.Stages))
                .Any(stage => stage.Attempts.Count > 0 && stage.Attempts[^1].State == TaskWorkflowAttemptState.Running)) == true;
    }

    private static PreparedTask SettleOrphanedTask(PreparedTask task, DateTimeOffset now)
    {
        const string summary = "Previous execution was interrupted when DevAgents stopped. Click Start to resume.";
        var updatedRevisions = task.WorkflowRevisions!
            .Select(rev => rev with
            {
                Stages = rev.Stages.Select(SettleStage).ToArray(),
                Slices = rev.Slices.Select(slice => slice with { Stages = slice.Stages.Select(SettleStage).ToArray(), }).ToArray(),
            })
            .ToArray();
        return task with { WorkflowRevisions = updatedRevisions, };

        TaskWorkflowStage SettleStage(TaskWorkflowStage stage)
        {
            return stage.Attempts.Count > 0 && stage.Attempts[^1].State == TaskWorkflowAttemptState.Running
                ? FinishLastAttempt(
                    stage,
                    TaskWorkflowAttemptState.Interrupted,
                    summary,
                    [],
                    null,
                    stage.Attempts[^1].CandidateRevision,
                    now)
                : stage;
        }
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
        string? checkout = null;
        var cts = entry.Cancellation;
        try
        {
            var token = cts.Token;
            var location = await ResolveProjectLocationAsync(root, projectStateId, project, token).ConfigureAwait(false);
            if (location is null || location.Value.ProjectStateId != projectStateId)
            {
                return;
            }

            checkout = location.Value.Checkout;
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

            var targetRevision = string.IsNullOrWhiteSpace(task.Current.PlanningRevision)
                || task.Current.PlanningRevision == "manual-draft"
                ? task.Current.TargetBranch
                : task.Current.PlanningRevision;
            var baseCommitSha = await ResolveHeadShaAsync(checkout, targetRevision, token).ConfigureAwait(false);
            var inferredProfile = TaskWorkflowProfileClassifier.InferDefault(task.Current);
            var contextMap = BuildContextMap(project, task.Current.TargetBranch, baseCommitSha);
            var outputLanguage = workspace.ResolveEffectiveOutputLanguage(project, appearance?.State.ResolvedCulture);
            var setup = ResolveSetupObservation(project);

            var replanRound = 0;
            var reviewRound = 0;
            string? replanReviewFindings = null;
            string? replanDiffStat = null;

            while (true)
            {
                token.ThrowIfCancellationRequested();

                // 2. Ensure active TaskWorkflowRevision matches current DefinitionRevision.
                var workflow = await EnsureActiveWorkflowRevisionAsync(
                    projectStateId, project, checkout, task, inferredProfile, token).ConfigureAwait(false);

                // 3. Planning Stage BEFORE creating writable worktree.
                var planningStage = workflow.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Planning);
                if (planningStage is not null && !IsStagePassed(planningStage))
                {
                    (task, workflow) = await ExecutePlanningStageAsync(
                        location.Value.WorkspaceId, projectStateId, project, checkout, checkout,
                        baseCommitSha, task, workflow, planningStage, contextMap, outputLanguage,
                        replanReviewFindings, replanDiffStat, token).ConfigureAwait(false);
                    replanReviewFindings = null;
                    replanDiffStat = null;
                }

                var profile = workflow.Profile ?? inferredProfile;
                var branchName = ResolveTaskBranchName(task, profile);

                // 4. Post-Plan Worktree Allocation using the resolved branch name.
                var worktree = await worktrees.EnsureWorktreeAsync(
                    checkout, taskId, branchName, task.Current.TargetBranch, targetRevision,
                    readOnly: profile == TaskWorkflowProfile.Investigation, token).ConfigureAwait(false);
                worktreePath = worktree.WorktreePath;

                // 5. Open Draft PR immediately after Plan when PR delivery & remote token are available.
                task = await EnsureInitialDraftPullRequestAsync(
                    projectStateId, project, checkout, task, branchName, worktree.WorktreePath,
                    worktree.BaseCommitSha, profile, token).ConfigureAwait(false);

                // 6. Execute Slices + Deterministic Verification (with bounded slice rework on verify failure).
                var (afterVerifyTask, afterVerifyWorkflow, verifiedOk, verificationSummary) =
                    await ExecuteSlicesAndVerificationAsync(
                        location.Value.WorkspaceId, projectStateId, project, checkout, worktree,
                        task, workflow, profile, setup, contextMap, outputLanguage, wipPatchPath, token)
                        .ConfigureAwait(false);
                task = afterVerifyTask;
                workflow = afterVerifyWorkflow;
                if (!verifiedOk)
                {
                    return;
                }

                // 7. Independent Review Stage (optional/off by default for Investigation).
                var reviewStage = workflow.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Review);
                if (reviewStage is not null && !IsStagePassed(reviewStage))
                {
                    reviewRound++;
                    if (reviewRound > MAX_REVIEW_ROUNDS)
                    {
                        await SettleNeedsInputAsync(
                            projectStateId, project, checkout, taskId, workflow, reviewStage,
                            "Review loop budget exhausted. Owner confirmation required.", token).ConfigureAwait(false);
                        return;
                    }

                    var candidateSha = await ResolveHeadShaAsync(worktree.WorktreePath, worktree.BaseCommitSha, token)
                        .ConfigureAwait(false);
                    var diffStat = await worktrees.GetDiffStatAsync(worktree.WorktreePath, worktree.BaseCommitSha, token)
                        .ConfigureAwait(false);
                    var diffContent = await worktrees.GetDiffAsync(
                        worktree.WorktreePath, worktree.BaseCommitSha, MAX_REVIEW_DIFF_CHARS, token).ConfigureAwait(false);

                    var (afterReviewWorkflow, reviewOutcome) = await ExecuteReviewStageAsync(
                        location.Value.WorkspaceId, projectStateId, project, checkout, worktree.WorktreePath,
                        candidateSha, task, workflow, reviewStage, verificationSummary, diffStat, diffContent,
                        outputLanguage, token).ConfigureAwait(false);
                    workflow = afterReviewWorkflow;

                    if (reviewOutcome.Action == ReviewRouteAction.SliceRework)
                    {
                        workflow = await ReopenLastSliceForReworkAsync(
                            projectStateId, project, checkout, taskId, workflow, reviewOutcome.FindingsSummary, token)
                            .ConfigureAwait(false);
                        continue;
                    }

                    if (reviewOutcome.Action == ReviewRouteAction.Replan)
                    {
                        replanRound++;
                        if (replanRound > MAX_REPLAN_ROUNDS)
                        {
                            await SettleNeedsInputAsync(
                                projectStateId, project, checkout, taskId, workflow, reviewStage,
                                "Re-plan budget exhausted. Owner confirmation required.", token).ConfigureAwait(false);
                            return;
                        }

                        replanReviewFindings = reviewOutcome.FindingsSummary;
                        replanDiffStat = diffStat;
                        _ = await OpenNextWorkflowRevisionAsync(
                            projectStateId, project, checkout, taskId, task.Current.Revision, profile, token)
                            .ConfigureAwait(false);
                        task = await ReloadTaskAsync(projectStateId, project, checkout, taskId, token).ConfigureAwait(false);
                        continue;
                    }

                    if (reviewOutcome.Action != ReviewRouteAction.Approved)
                    {
                        return;
                    }
                }

                // 8. Final Delivery Stage (Harness, 0 AI tokens: timing summary, final push/PR update, mark Done).
                var deliveryStage = workflow.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Delivery);
                if (deliveryStage is not null && !IsStagePassed(deliveryStage))
                {
                    await ExecuteDeliveryStageAsync(
                        projectStateId, project, checkout, worktree, task, workflow, deliveryStage, branchName, profile, token)
                        .ConfigureAwait(false);
                }

                return;
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            await SettleInterruptedAsync(projectStateId, project, checkout, taskId, worktreePath, wipPatchPath).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            LastError = $"{exception.GetType().Name}: {exception.Message}";
            if (logger is not null)
            {
                LogWorkflowExecutionFailed(logger, exception, taskId, exception.Message);
            }

            await SettleFailedAsync(projectStateId, project, checkout, taskId, exception.Message).ConfigureAwait(false);
        }
        finally
        {
            _active.TryRemove(key, out _);
            entry.Dispose();
            completion.TrySetResult();
        }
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
            string wipPatchPath,
            CancellationToken cancellationToken)
    {
        var reworkRound = 0;
        string? pendingFailureDigest = null;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var passedSummaries = new List<string>();
            foreach (var slice in workflow.Slices)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var sliceProfile = slice.Profile ?? profile;
                var wipSummary = await ReadWipSummaryIfExistsAsync(wipPatchPath, cancellationToken).ConfigureAwait(false);
                var targetFiles = _sliceTargetFiles.TryGetValue((projectStateId, task.Id, slice.Id), out var mappedFiles)
                    ? mappedFiles
                    : ExtractScopePaths(task.Current.Scope);

                if (sliceProfile == TaskWorkflowProfile.CodeTdd)
                {
                    var (afterCodeWorkflow, codeOk, codeSummary) = await ExecuteCodeTddSliceAsync(
                        workspaceId, projectStateId, project, checkout, worktree.WorktreePath, worktree.BaseCommitSha,
                        task, workflow, slice, targetFiles, setup, contextMap, outputLanguage,
                        passedSummaries, pendingFailureDigest, cancellationToken).ConfigureAwait(false);
                    workflow = afterCodeWorkflow;
                    pendingFailureDigest = null;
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

                if (IsStagePassed(implStage))
                {
                    var passedSummary = implStage.Attempts.Count > 0
                        ? implStage.Attempts[^1].Summary ?? "Completed."
                        : "Completed.";
                    passedSummaries.Add($"Slice #{slice.Id} ({slice.Title}): {passedSummary}");
                    continue;
                }

                var (updatedWorkflow, sliceSucceeded, sliceSummary) = sliceProfile == TaskWorkflowProfile.Investigation
                    ? await ExecuteInvestigationSliceAsync(
                        workspaceId, projectStateId, project, checkout, worktree.WorktreePath, worktree.BaseCommitSha,
                        task, workflow, slice, implStage, contextMap, outputLanguage, pendingFailureDigest, cancellationToken)
                        .ConfigureAwait(false)
                    : await ExecuteDocumentationSliceAsync(
                        workspaceId, projectStateId, project, checkout, worktree.WorktreePath, worktree.BaseCommitSha,
                        task, workflow, slice, implStage, targetFiles, contextMap, outputLanguage,
                        passedSummaries, pendingFailureDigest, wipSummary, wipPatchPath, sliceProfile, cancellationToken)
                        .ConfigureAwait(false);
                workflow = updatedWorkflow;
                pendingFailureDigest = null;

                if (!sliceSucceeded)
                {
                    return (task, workflow, false, sliceSummary);
                }

                passedSummaries.Add($"Slice #{slice.Id} ({slice.Title}): {sliceSummary}");
            }

            var verificationStage = workflow.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Verification);
            if (verificationStage is null)
            {
                return (task, workflow, true, "Verification skipped.");
            }

            if (IsStagePassed(verificationStage))
            {
                return (task, workflow, true, verificationStage.Attempts[^1].Summary ?? "Verification passed.");
            }

            var candidateSha = await ResolveHeadShaAsync(worktree.WorktreePath, worktree.BaseCommitSha, cancellationToken)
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
                RunScript: profile == TaskWorkflowProfile.CodeTdd
                    || (profile == TaskWorkflowProfile.Documentation
                        && setup?.VerificationScriptPresent == true
                        && !string.IsNullOrWhiteSpace(setup.Configuration.VerificationScript)));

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
            workflow = await ReopenLastSliceForReworkAsync(
                projectStateId, project, checkout, task.Id, workflow, pendingFailureDigest, cancellationToken)
                .ConfigureAwait(false);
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

    private async Task<TaskWorkflowRevision> OpenNextWorkflowRevisionAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        int definitionRevision,
        TaskWorkflowProfile profile,
        CancellationToken cancellationToken)
    {
        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var current = claim.Data.Tasks.Single(item => item.Id == taskId);
        var nextRevisionNumber = (current.WorkflowRevisions?.Count ?? 0) + 1;
        var planningStage = new TaskWorkflowStage(1, "Planning", TaskWorkflowStageKind.Planning, []);
        var created = new TaskWorkflowRevision(nextRevisionNumber, definitionRevision, [planningStage,], [], profile);
        var updatedTask = current with { WorkflowRevisions = [.. current.WorkflowRevisions ?? [], created,], };
        await CommitTaskAsync(claim, updatedTask, cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, taskId, planningStage.Title, $"Opened workflow r{nextRevisionNumber}");
        return created;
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
            task.Current,
            contextMap,
            outputLanguage,
            workflow.Profile ?? TaskWorkflowProfileClassifier.InferDefault(task.Current),
            priorReviewFindings,
            diffStat);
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

        var progress = CreateThrottledProgress(projectStateId, project, task.Id, planningStage.Title);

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
            var sliceStages = new List<TaskWorkflowStage>();
            if (sliceProfile == TaskWorkflowProfile.CodeTdd)
            {
                sliceStages.Add(new TaskWorkflowStage(nextStageId++, $"Red · {slicePlan.Title}", TaskWorkflowStageKind.Test, []));
                sliceStages.Add(new TaskWorkflowStage(
                    nextStageId++, $"Green · {slicePlan.Title}", TaskWorkflowStageKind.Implementation, []));
            }
            else if (sliceProfile == TaskWorkflowProfile.Investigation)
            {
                sliceStages.Add(new TaskWorkflowStage(
                    nextStageId++, $"Investigate · {slicePlan.Title}", TaskWorkflowStageKind.Implementation, []));
            }
            else
            {
                sliceStages.Add(new TaskWorkflowStage(
                    nextStageId++, $"Author · {slicePlan.Title}", TaskWorkflowStageKind.Implementation, []));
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
            stagesAfterPlanning.Add(new(nextStageId++, "Review", TaskWorkflowStageKind.Review, []));
        }

        stagesAfterPlanning.Add(new(nextStageId, "Delivery", TaskWorkflowStageKind.Delivery, []));

        var planSummary = string.IsNullOrWhiteSpace(plan.Rationale)
            ? $"Planned {slices.Count} slice(s) under {resolvedProfile} profile."
            : plan.Rationale;

        var resolvedBranch = ResolveTaskBranchName(task, resolvedProfile, plan.BranchName);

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

        var remainingStages = targetRev.Stages.Where(s =>
            s.Id != planningStage.Id
            && s.Kind is not (TaskWorkflowStageKind.Verification or TaskWorkflowStageKind.Review or TaskWorkflowStageKind.Delivery));
        var updatedRevision = targetRev with
        {
            Profile = resolvedProfile,
            Stages = [.. remainingStages, updatedPlanning, .. stagesAfterPlanning,],
            Slices = slices,
        };
        var updatedTask = ReplaceWorkflowRevision(currentTask, updatedRevision) with { WorktreeBranch = resolvedBranch, };
        await CommitTaskAsync(claim, updatedTask, cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, task.Id, planningStage.Title, planSummary);
        return (updatedTask, updatedRevision);
    }

    private async Task<PreparedTask> EnsureInitialDraftPullRequestAsync(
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
            return await SaveDeliveryRecordAsync(projectStateId, project, checkout, task.Id, localRecord, cancellationToken)
                .ConfigureAwait(false);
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
            return await SaveDeliveryRecordAsync(projectStateId, project, checkout, task.Id, offlineRecord, cancellationToken)
                .ConfigureAwait(false);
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
            return await SaveDeliveryRecordAsync(projectStateId, project, checkout, task.Id, record, cancellationToken)
                .ConfigureAwait(false);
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
            return await SaveDeliveryRecordAsync(projectStateId, project, checkout, task.Id, fallbackRecord, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task<(TaskWorkflowRevision Workflow, bool Succeeded, string Summary)> ExecuteCodeTddSliceAsync(
        Guid workspaceId,
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        string worktreePath,
        string baseCommitSha,
        PreparedTask task,
        TaskWorkflowRevision workflow,
        TaskImplementationSlice slice,
        IReadOnlyList<string> targetFiles,
        ProjectSetupObservation? setup,
        string contextMap,
        ResolvedOutputLanguage outputLanguage,
        IReadOnlyList<string> passedSummaries,
        string? failureDigest,
        CancellationToken cancellationToken)
    {
        var redStage = slice.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Test);
        var greenStage = slice.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Implementation);
        string? redSessionId = null;
        string? redSummary = null;

        if (redStage is not null && !IsStagePassed(redStage))
        {
            var redPrompt = CodeSlicePromptBuilder.BuildRed(
                task.Current, slice, targetFiles, contextMap, outputLanguage, passedSummaries, failureDigest);
            var redPermit = new DispatchPermit(
                workspaceId, projectStateId, project, task.Id, task.Current.Revision, task.Current.TargetBranch,
                worktreePath,
                AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode | AgentEffect.WriteWorktreeTests,
                readOnlyFrame: false,
                time.GetUtcNow());

            workflow = await AppendAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, redStage.Id,
                new TaskWorkflowAttempt(
                    redStage.Attempts.Count + 1,
                    TaskWorkflowAttemptState.Running,
                    TaskWorkflowActor.Agent,
                    time.GetUtcNow(),
                    null,
                    baseCommitSha,
                    $"Writing Red tests for {slice.Title}.",
                    []),
                cancellationToken).ConfigureAwait(false);
            RaiseWorkflowChanged(projectStateId, project, task.Id, redStage.Title, "Writing failing tests...");

            var redResult = await agents.ExecuteStageAsync(
                redPermit, redPrompt, null, null, null,
                workspace.ResolveEffectiveAgentAssignment(project, AgentRole.TestEngineer)
                    ?? workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Developer),
                cancellationToken, stallTimeout: _defaultStallTimeout).ConfigureAwait(false);
            if (redResult.Status == AgentRunStatus.Canceled || cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            if (redResult.Status != AgentRunStatus.Completed)
            {
                var err = redResult.Diagnostic ?? $"Red test authoring ended with {redResult.Status}.";
                workflow = await CompleteAttemptAsync(
                    projectStateId, project, checkout, task.Id, workflow.Revision, redStage.Id,
                    TaskWorkflowAttemptState.Failed, err, [], redResult, baseCommitSha, cancellationToken)
                    .ConfigureAwait(false);
                return (workflow, false, err);
            }

            var redVerify = await verifier.VerifyAsync(
                new TaskVerificationRequest(
                    projectStateId, worktreePath, baseCommitSha, baseCommitSha, TaskWorkflowProfile.CodeTdd,
                    targetFiles, setup?.Configuration.VerificationScript, setup?.VerificationScriptBlobSha,
                    RunScript: !string.IsNullOrWhiteSpace(setup?.Configuration.VerificationScript),
                    ExpectBehavioralFailure: true),
                cancellationToken).ConfigureAwait(false);
            if (!redVerify.Passed)
            {
                workflow = await CompleteAttemptAsync(
                    projectStateId, project, checkout, task.Id, workflow.Revision, redStage.Id,
                    TaskWorkflowAttemptState.Failed, redVerify.FailureDigest ?? redVerify.Summary,
                    [new(TaskWorkflowEvidenceKind.Verified, redVerify.Summary, redVerify.ArtifactReference, baseCommitSha),],
                    redResult, baseCommitSha, cancellationToken).ConfigureAwait(false);
                return (workflow, false, redVerify.FailureDigest ?? redVerify.Summary);
            }

            var redCommit = await worktrees.CommitCheckpointAsync(
                worktreePath,
                string.Create(CultureInfo.InvariantCulture, $"test(task-&{task.Id}): {slice.Title}"),
                null,
                documentationOnly: false,
                cancellationToken).ConfigureAwait(false);
            if (redCommit.FrameViolation is not null)
            {
                workflow = await CompleteAttemptAsync(
                    projectStateId, project, checkout, task.Id, workflow.Revision, redStage.Id,
                    TaskWorkflowAttemptState.Failed, redCommit.FrameViolation, [], redResult, baseCommitSha, cancellationToken)
                    .ConfigureAwait(false);
                return (workflow, false, redCommit.FrameViolation);
            }

            redSessionId = redResult.SessionId;
            redSummary = redResult.FinalResponse ?? redVerify.Summary;
            workflow = await CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, redStage.Id,
                TaskWorkflowAttemptState.Passed, redSummary,
                [new(TaskWorkflowEvidenceKind.Verified, redVerify.Summary, redCommit.CommitSha, redCommit.CommitSha),],
                redResult, redCommit.CommitSha, cancellationToken).ConfigureAwait(false);
            RaiseWorkflowChanged(projectStateId, project, task.Id, redStage.Title, redSummary);
        }
        else if (redStage is { Attempts.Count: > 0, })
        {
            redSessionId = redStage.Attempts[^1].SessionId;
            redSummary = redStage.Attempts[^1].Summary;
        }

        if (greenStage is null || IsStagePassed(greenStage))
        {
            var existingGreenSummary = greenStage is { Attempts.Count: > 0, } ? greenStage.Attempts[^1].Summary : null;
            return (workflow, true, existingGreenSummary ?? redSummary ?? "Completed.");
        }

        var greenPrompt = CodeSlicePromptBuilder.BuildGreen(
            task.Current, slice, targetFiles, contextMap, outputLanguage, redSummary, failureDigest);
        var greenPermit = new DispatchPermit(
            workspaceId, projectStateId, project, task.Id, task.Current.Revision, task.Current.TargetBranch,
            worktreePath,
            AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode | AgentEffect.WriteWorktreeCode
                | AgentEffect.WriteWorktreeTests,
            readOnlyFrame: false,
            time.GetUtcNow());

        workflow = await AppendAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, greenStage.Id,
            new TaskWorkflowAttempt(
                greenStage.Attempts.Count + 1,
                TaskWorkflowAttemptState.Running,
                TaskWorkflowActor.Agent,
                time.GetUtcNow(),
                null,
                baseCommitSha,
                $"Implementing Green code for {slice.Title}.",
                []),
            cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, task.Id, greenStage.Title, "Implementing code...");

        var greenResult = await agents.ExecuteStageAsync(
            greenPermit, greenPrompt, null, null, null,
            workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Developer),
            cancellationToken, resumeSessionId: redSessionId, stallTimeout: _defaultStallTimeout)
            .ConfigureAwait(false);
        if (greenResult.Status == AgentRunStatus.Canceled || cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (greenResult.Status != AgentRunStatus.Completed)
        {
            var err = greenResult.Diagnostic ?? $"Green implementation ended with {greenResult.Status}.";
            workflow = await CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, greenStage.Id,
                TaskWorkflowAttemptState.Failed, err, [], greenResult, baseCommitSha, cancellationToken).ConfigureAwait(false);
            return (workflow, false, err);
        }

        var greenVerify = await verifier.VerifyAsync(
            new TaskVerificationRequest(
                projectStateId, worktreePath, baseCommitSha, baseCommitSha, TaskWorkflowProfile.CodeTdd,
                targetFiles, setup?.Configuration.VerificationScript, setup?.VerificationScriptBlobSha,
                RunScript: !string.IsNullOrWhiteSpace(setup?.Configuration.VerificationScript)),
            cancellationToken).ConfigureAwait(false);
        if (!greenVerify.Passed)
        {
            workflow = await CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, greenStage.Id,
                TaskWorkflowAttemptState.Failed, greenVerify.FailureDigest ?? greenVerify.Summary,
                [new(TaskWorkflowEvidenceKind.Verified, greenVerify.Summary, greenVerify.ArtifactReference, baseCommitSha),],
                greenResult, baseCommitSha, cancellationToken).ConfigureAwait(false);
            return (workflow, false, greenVerify.FailureDigest ?? greenVerify.Summary);
        }

        var greenCommit = await worktrees.CommitCheckpointAsync(
            worktreePath,
            string.Create(CultureInfo.InvariantCulture, $"feat(task-&{task.Id}): {slice.Title}"),
            null,
            documentationOnly: false,
            cancellationToken).ConfigureAwait(false);
        if (greenCommit.FrameViolation is not null)
        {
            workflow = await CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, greenStage.Id,
                TaskWorkflowAttemptState.Failed, greenCommit.FrameViolation, [], greenResult, baseCommitSha, cancellationToken)
                .ConfigureAwait(false);
            return (workflow, false, greenCommit.FrameViolation);
        }

        var greenSummary = greenResult.FinalResponse ?? greenVerify.Summary;
        workflow = await CompleteAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, greenStage.Id,
            TaskWorkflowAttemptState.Passed, greenSummary,
            [new(TaskWorkflowEvidenceKind.Verified, greenVerify.Summary, greenCommit.CommitSha, greenCommit.CommitSha),],
            greenResult, greenCommit.CommitSha, cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, task.Id, greenStage.Title, greenSummary);
        return (workflow, true, greenSummary);
    }

    private async Task<(TaskWorkflowRevision Workflow, bool Succeeded, string Summary)> ExecuteInvestigationSliceAsync(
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
        string contextMap,
        ResolvedOutputLanguage outputLanguage,
        string? failureDigest,
        CancellationToken cancellationToken)
    {
        workflow = await AppendAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, stage.Id,
            new TaskWorkflowAttempt(
                stage.Attempts.Count + 1,
                TaskWorkflowAttemptState.Running,
                TaskWorkflowActor.Agent,
                time.GetUtcNow(),
                null,
                baseCommitSha,
                $"Investigating {slice.Title}.",
                []),
            cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, task.Id, stage.Title, "Investigating...");

        var prompt = InvestigationPromptBuilder.Build(task.Current, contextMap, outputLanguage, failureDigest);
        var permit = new DispatchPermit(
            workspaceId, projectStateId, project, task.Id, task.Current.Revision, task.Current.TargetBranch,
            worktreePath, AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode, readOnlyFrame: true,
            time.GetUtcNow());

        var result = await agents.ExecuteStageAsync(
            permit, prompt, null, null, null,
            workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Developer),
            cancellationToken, stallTimeout: _defaultStallTimeout).ConfigureAwait(false);

        if (result.Status == AgentRunStatus.Canceled || cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (result.Status != AgentRunStatus.Completed || string.IsNullOrWhiteSpace(result.FinalResponse))
        {
            var err = result.Diagnostic ?? $"Investigation ended with {result.Status}.";
            workflow = await CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, stage.Id,
                TaskWorkflowAttemptState.Failed, err, [], result, baseCommitSha, cancellationToken).ConfigureAwait(false);
            return (workflow, false, err);
        }

        var summary = result.FinalResponse.Trim();
        workflow = await CompleteAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, stage.Id,
            TaskWorkflowAttemptState.Passed, summary,
            [new(TaskWorkflowEvidenceKind.Assessed, "Investigation findings recorded.", result.RunId ?? result.SessionId, baseCommitSha),],
            result, baseCommitSha, cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, task.Id, stage.Title, "Investigation complete.");
        return (workflow, true, summary);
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

        var progress = CreateThrottledProgress(projectStateId, project, task.Id, stage.Title);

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

    private async Task<(TaskWorkflowRevision Workflow, ReviewOutcome Outcome)> ExecuteReviewStageAsync(
        Guid workspaceId,
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        string worktreePath,
        string candidateSha,
        PreparedTask task,
        TaskWorkflowRevision workflow,
        TaskWorkflowStage reviewStage,
        string verificationSummary,
        string diffStat,
        string diffContent,
        ResolvedOutputLanguage outputLanguage,
        CancellationToken cancellationToken)
    {
        workflow = await AppendAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, reviewStage.Id,
            new TaskWorkflowAttempt(
                reviewStage.Attempts.Count + 1,
                TaskWorkflowAttemptState.Running,
                TaskWorkflowActor.Agent,
                time.GetUtcNow(),
                null,
                candidateSha,
                "Running independent review.",
                []),
            cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, task.Id, reviewStage.Title, "Reviewing candidate...");

        var contextMap = BuildContextMap(project, task.Current.TargetBranch, candidateSha, ProjectContextRole.Reviewer);
        var prompt = TaskReviewPromptBuilder.Build(
            task.Current, candidateSha, verificationSummary, diffStat, diffContent, contextMap, outputLanguage);
        var schema = AgentReviewJsonContext.Default.TaskReviewPayload.GetJsonSchemaAsNode(
            new JsonSchemaExporterOptions() { TreatNullObliviousAsNonNullable = true, });
        using var schemaDoc = JsonDocument.Parse(schema.ToJsonString());

        var permit = new DispatchPermit(
            workspaceId, projectStateId, project, task.Id, task.Current.Revision, task.Current.TargetBranch,
            worktreePath, AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode, readOnlyFrame: true,
            time.GetUtcNow());
        var roleAssignment = workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Reviewer);
        var result = await agents.ExecuteStageAsync(
            permit, prompt, null, schemaDoc.RootElement.Clone(), null, roleAssignment, cancellationToken,
            stallTimeout: _defaultStallTimeout).ConfigureAwait(false);

        if (result.Status == AgentRunStatus.Canceled || cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (result.Status != AgentRunStatus.Completed || string.IsNullOrWhiteSpace(result.FinalResponse))
        {
            var reason = result.Diagnostic ?? $"Review ended with status {result.Status}.";
            workflow = await CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, reviewStage.Id,
                TaskWorkflowAttemptState.Failed, reason, [], result, candidateSha, cancellationToken).ConfigureAwait(false);
            return (workflow, new(ReviewRouteAction.Failed, reason));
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
            _ => TaskWorkflowAttemptState.Failed,
        };

        workflow = await CompleteAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, reviewStage.Id,
            attemptState, payload.Summary,
            [new(TaskWorkflowEvidenceKind.Assessed, findingsText, result.RunId ?? result.SessionId, candidateSha),],
            result, candidateSha, cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, task.Id, reviewStage.Title, payload.Summary);
        return (workflow, new(action, findingsText));
    }

    private async Task ExecuteDeliveryStageAsync(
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
        workflow = await AppendAttemptAsync(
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
        RaiseWorkflowChanged(projectStateId, project, task.Id, deliveryStage.Title, "Finalizing delivery...");

        var effectiveMode = ResolveDeliveryMode(project, task);
        var diffStat = await worktrees.GetDiffStatAsync(worktree.WorktreePath, worktree.BaseCommitSha, cancellationToken)
            .ConfigureAwait(false);

        // Compute timing including the in-progress delivery stage duration up to now.
        var now = time.GetUtcNow();
        var latestAttempt = workflow.Stages.Single(s => s.Id == deliveryStage.Id).Attempts[^1];
        var deliveryElapsed = now > latestAttempt.StartedAt ? (now - latestAttempt.StartedAt).TotalSeconds : 0;
        var totalSeconds = Math.Round(TaskWorkflowTimingSummary.CalculateTotalSeconds(task, workflow.Revision) + deliveryElapsed, 2);

        task = await ReloadTaskAsync(projectStateId, project, checkout, task.Id, cancellationToken).ConfigureAwait(false);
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
        _ = await SaveDeliveryRecordAsync(projectStateId, project, checkout, task.Id, record, cancellationToken)
            .ConfigureAwait(false);

        var summary = prUrl is not null
            ? $"Delivered Draft PR #{prNumber} ({totalSeconds:0.##}s)."
            : $"Delivered candidate `{ShortSha(candidateSha)}` on `{branchName}` ({totalSeconds:0.##}s).";
        _ = await CompleteAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, deliveryStage.Id,
            TaskWorkflowAttemptState.Passed, summary,
            [new(TaskWorkflowEvidenceKind.Verified, summary, artifactRef, candidateSha),],
            null, candidateSha, cancellationToken).ConfigureAwait(false);

        RaiseWorkflowChanged(projectStateId, project, task.Id, deliveryStage.Title, summary);
        await PublishActivityAsync(
            projectStateId, project, task, AgentActivityRole.Coordinator,
            AgentActivityEventKind.TaskCompleted, AgentActivityAttention.Informational,
            summary, cancellationToken).ConfigureAwait(false);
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
        _ = await AppendAttemptAsync(
            projectStateId, project, checkout, taskId, workflow.Revision, stage.Id,
            new TaskWorkflowAttempt(
                stage.Attempts.Count + 1,
                TaskWorkflowAttemptState.NeedsInput,
                TaskWorkflowActor.Harness,
                time.GetUtcNow(),
                time.GetUtcNow(),
                null,
                reason,
                []),
            cancellationToken).ConfigureAwait(false);
        RaiseWorkflowChanged(projectStateId, project, taskId, stage.Title, reason);
    }

    private async Task<PreparedTask> SaveDeliveryRecordAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        TaskDeliveryRecord record,
        CancellationToken cancellationToken)
    {
        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var current = claim.Data.Tasks.Single(item => item.Id == taskId);
        var updated = current with { Delivery = record, WorktreeBranch = record.BranchName, };
        await CommitTaskAsync(claim, updated, cancellationToken).ConfigureAwait(false);
        return updated;
    }

    private async Task<PreparedTask> ReloadTaskAsync(
        Guid projectStateId, RepositoryIdentity project, string checkout, int taskId, CancellationToken cancellationToken)
    {
        var data = await store.ReadAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        return data.Tasks.Single(item => item.Id == taskId);
    }

    private static string ResolveTaskBranchName(PreparedTask task, TaskWorkflowProfile profile, string? plannedBranchName = null)
    {
        var candidate = TaskBranchNamer.SanitizeBranchName(task.Current.WorktreeBranch)
            ?? TaskBranchNamer.SanitizeBranchName(task.WorktreeBranch)
            ?? TaskBranchNamer.SanitizeBranchName(plannedBranchName);
        return candidate ?? TaskBranchNamer.Generate(task.Id, profile, task.Current.Title);
    }

    private TaskDeliveryMode ResolveDeliveryMode(RepositoryIdentity project, PreparedTask task)
    {
        if (task.Current.DeliveryMode is { } explicitMode)
        {
            return explicitMode;
        }

        return workspace.ResolveEffectiveDefaultDeliveryMode(project);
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

        await SettleRunningAttemptAsync(
            projectStateId, project, checkout, taskId, TaskWorkflowAttemptState.Interrupted, "Paused by owner.")
            .ConfigureAwait(false);
    }

    private async Task SettleFailedAsync(
        Guid projectStateId, RepositoryIdentity project, string? checkout, int taskId, string reason)
    {
        await SettleRunningAttemptAsync(projectStateId, project, checkout, taskId, TaskWorkflowAttemptState.Failed, reason)
            .ConfigureAwait(false);
    }

    private async Task SettleRunningAttemptAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string? checkout,
        int taskId,
        TaskWorkflowAttemptState terminalState,
        string summary)
    {
        var resolvedCheckout = checkout;
        if (string.IsNullOrWhiteSpace(resolvedCheckout))
        {
            var location = ResolveProjectLocation(project);
            if (location is null || location.Value.ProjectStateId != projectStateId)
            {
                return;
            }

            resolvedCheckout = location.Value.Checkout;
        }

        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, resolvedCheckout, CancellationToken.None)
            .ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var task = claim.Data.Tasks.SingleOrDefault(item => item.Id == taskId);
        if (task is null)
        {
            return;
        }

        var now = time.GetUtcNow();
        if (task.WorkflowRevisions is not { Count: > 0, })
        {
            if (terminalState != TaskWorkflowAttemptState.Failed)
            {
                return;
            }

            var failedAttempt = new TaskWorkflowAttempt(
                1,
                TaskWorkflowAttemptState.Failed,
                TaskWorkflowActor.Harness,
                now,
                now,
                task.Current.PlanningRevision,
                summary,
                []);
            var stage = new TaskWorkflowStage(1, "Planning", TaskWorkflowStageKind.Planning, [failedAttempt,]);
            var created = new TaskWorkflowRevision(
                1, task.Current.Revision, [stage,], [], TaskWorkflowProfileClassifier.InferDefault(task.Current));
            await CommitTaskAsync(
                claim, task with { WorkflowRevisions = [created,], }, CancellationToken.None).ConfigureAwait(false);
            RaiseWorkflowChanged(projectStateId, project, taskId, stage.Title, summary);
            return;
        }

        var latest = task.WorkflowRevisions[^1];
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
            if (terminalState != TaskWorkflowAttemptState.Failed)
            {
                return;
            }

            var hasRecordedFailure = latest.Stages
                .Concat(latest.Slices.SelectMany(slice => slice.Stages))
                .Any(stage => stage.Attempts.Count > 0 && stage.Attempts[^1].State == TaskWorkflowAttemptState.Failed);
            if (hasRecordedFailure)
            {
                return;
            }

            var nextStageId = latest.Stages.Concat(latest.Slices.SelectMany(slice => slice.Stages))
                .Select(stage => stage.Id)
                .DefaultIfEmpty(0)
                .Max() + 1;
            var failedAttempt = new TaskWorkflowAttempt(
                1,
                TaskWorkflowAttemptState.Failed,
                TaskWorkflowActor.Harness,
                now,
                now,
                task.Current.PlanningRevision,
                summary,
                []);
            var errorStage = new TaskWorkflowStage(nextStageId, "Execution Error", TaskWorkflowStageKind.Planning, [failedAttempt,]);
            updatedRevision = latest with { Stages = [.. latest.Stages, errorStage,], };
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

    private string BuildContextMap(
        RepositoryIdentity project, string branch, string revision, ProjectContextRole role = ProjectContextRole.Planner)
    {
        var setup = ResolveSetupObservation(project);
        if (setup is not null)
        {
            return ProjectContextMapBuilder.BuildPromptContext(setup, role, hasReadTools: true);
        }

        var shortSha = revision.Length > 10 ? revision[..10] : revision;
        return $"## Repository Context Map\n\nBranch: `{branch}` (`{shortSha}`) · Verification script: not configured";
    }

    private async Task<(Guid WorkspaceId, Guid ProjectStateId, string Checkout)?> ResolveProjectLocationAsync(
        string root, Guid projectStateId, RepositoryIdentity project, CancellationToken cancellationToken)
    {
        var active = ResolveProjectLocation(project);
        if (active is not null && active.Value.ProjectStateId == projectStateId
            && WorkspacePaths.SamePath(root, workspace.State.Root))
        {
            return active;
        }

        var preview = await workspace.ReadCatalogPreviewAsync(root, cancellationToken).ConfigureAwait(false);
        var registration = preview.Projects
            .Select(item => item.Project.Registration)
            .FirstOrDefault(item => item.Identity == project && item.ProjectStateId == projectStateId);
        if (registration is null)
        {
            return null;
        }

        return (registration.ProjectStateId, registration.ProjectStateId, WorkspacePaths.Resolve(root, registration.CheckoutPath));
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

    private SynchronousProgress<AgentRunEvent> CreateThrottledProgress(
        Guid projectStateId, RepositoryIdentity project, int taskId, string stageTitle)
    {
        var lastEmitted = DateTimeOffset.MinValue;
        var gate = new Lock();
        return new(evt =>
        {
            if (string.IsNullOrWhiteSpace(evt.Text))
            {
                return;
            }

            var now = time.GetUtcNow();
            lock (gate)
            {
                if (now - lastEmitted < _liveProgressThrottle)
                {
                    return;
                }

                lastEmitted = now;
            }

            RaiseWorkflowChanged(projectStateId, project, taskId, stageTitle, evt.Text.Trim(), TaskWorkflowChangeKind.LiveProgress);
        });
    }

    private void RaiseWorkflowChanged(
        in Guid projectStateId, RepositoryIdentity project, int taskId, string? stageTitle = null, string? message = null,
        TaskWorkflowChangeKind kind = TaskWorkflowChangeKind.StateChanged)
    {
        WorkflowChanged?.Invoke(this, new(projectStateId, project, taskId, stageTitle, message, kind));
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

    private enum ReviewRouteAction
    {
        Approved = 0,

        SliceRework = 1,

        Replan = 2,

        Escalate = 3,

        Failed = 4,
    }

    private sealed record ReviewOutcome(ReviewRouteAction Action, string FindingsSummary);

    private sealed record WorkflowDispatchItem(
        (Guid ProjectStateId, int TaskId) Key,
        string Root,
        Guid ProjectStateId,
        RepositoryIdentity Project,
        int TaskId,
        TaskValidationHandler ValidateTask,
        ActiveExecution Entry,
        TaskCompletionSource Completion);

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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped remote Draft PR sync for Task &{TaskId}: {Message}")]
    private static partial void LogDraftPrSkipped(ILogger logger, Exception exception, int taskId, string message);
}