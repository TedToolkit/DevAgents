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
using DevAgents.Application.Runtimes;
using DevAgents.Application.Workspaces;

using Microsoft.Extensions.Logging;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Tasks;

[Singleton]
public sealed partial class TaskWorkflowExecutionCoordinator : ITaskWorkflowExecutor, IDisposable
{
    private const int MAX_SLICE_REWORK_ROUNDS = 2;

    private const int MAX_REPLAN_ROUNDS = 3;

    private const int MAX_REVIEW_ROUNDS = 6;

    private const int MAX_REVIEW_DIFF_CHARS = 24_000;

    private static readonly TimeSpan _liveProgressThrottle = TimeSpan.FromMilliseconds(300);

    private readonly WorkspaceService _workspace;

    private readonly ITaskRepository _store;

    private readonly IAgentExecutionGateway _agents;

    private readonly ITaskWorktreeManager _worktrees;

    private readonly ITaskVerificationRunner _verifier;

    private readonly TimeProvider _time;

    private readonly IAppearanceService? _appearance;

    private readonly ILogger<TaskWorkflowExecutionCoordinator>? _logger;

    private readonly IAgentActivityService? _activity;

    private readonly TaskWorkflowStateStore _stateStore;

    private readonly TaskWorkflowDeliveryExecutor _deliveryExecutor;

    private readonly TaskWorkflowSliceExecutor _sliceExecutor;

    private readonly RuntimeService? _runtime;

    private readonly ConcurrentDictionary<(Guid ProjectStateId, int TaskId), ActiveExecution> _active = [];

    private readonly ConcurrentDictionary<(Guid ProjectStateId, int TaskId, int SliceId), IReadOnlyList<string>> _sliceTargetFiles = [];

    private readonly ConcurrentDictionary<(Guid ProjectStateId, string Checkout), byte> _reconciledProjects = [];

    private readonly Channel<WorkflowDispatchItem> _dispatchChannel = Channel.CreateUnbounded<WorkflowDispatchItem>(
        new UnboundedChannelOptions() { SingleReader = true, SingleWriter = false, });

    private readonly Lock _workerLock = new();

    private TaskCompletionSource _capacitySignal = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private int _runningTaskCount;

    private Task? _dispatcherTask;

    private bool _disposed;

    public TaskWorkflowExecutionCoordinator(
        WorkspaceService workspace,
        ITaskRepository store,
        IAgentExecutionGateway agents,
        ITaskWorktreeManager worktrees,
        ITaskVerificationRunner verifier,
        TimeProvider time,
        IAppearanceService? appearance = null,
        ILogger<TaskWorkflowExecutionCoordinator>? logger = null,
        IAgentActivityService? activity = null,
        ITaskDeliveryPublisher? deliveryPublisher = null,
        RuntimeService? runtime = null)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(agents);
        ArgumentNullException.ThrowIfNull(worktrees);
        ArgumentNullException.ThrowIfNull(verifier);
        ArgumentNullException.ThrowIfNull(time);
        _workspace = workspace;
        _store = store;
        _agents = agents;
        _worktrees = worktrees;
        _verifier = verifier;
        _time = time;
        _appearance = appearance;
        _logger = logger;
        _activity = activity;
        _runtime = runtime;
        if (_runtime is not null)
        {
            _runtime.Changed += OnRuntimeChanged;
        }

        _stateStore = new(store, time, RaiseStateChanged);
        _deliveryExecutor = new(
            workspace, worktrees, deliveryPublisher, _stateStore, time, logger, RaiseStateChanged, PublishActivityAsync);
        _sliceExecutor = new(
            workspace, agents, worktrees, verifier, _stateStore, time,
            CreateThrottledProgress, RaiseStateChanged);
    }

    public event EventHandler<TaskWorkflowChangedEventArgs>? WorkflowChanged;

    internal string? LastError { get; private set; }

    [Singleton<ITaskWorkflowExecutor>]
    internal static ITaskWorkflowExecutor AsExecutor(TaskWorkflowExecutionCoordinator coordinator)
    {
        return coordinator;
    }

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

        await _stateStore.ReconcileOrphanedProjectRunsAsync(
            projectStateId,
            project,
            checkout,
            taskId => _active.ContainsKey((projectStateId, taskId)),
            cancellationToken).ConfigureAwait(false);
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

        await _worktrees.RemoveWorktreeAsync(checkout, taskId, branchName, cancellationToken).ConfigureAwait(false);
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
            PulseCapacityLocked();
        }

        if (_runtime is not null)
        {
            _runtime.Changed -= OnRuntimeChanged;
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
        if (_dispatcherTask is not null)
        {
            return;
        }

        var dispatcher = Task.Run(ProcessDispatchQueueAsync);
        _ = dispatcher.ContinueWith(
            t =>
            {
                if (_logger is null || t.Exception is null)
                {
                    return;
                }

                LogWorkflowExecutionFailed(_logger, t.Exception, 0, t.Exception.GetBaseException().Message);
            },
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);
        _dispatcherTask = dispatcher;
    }

    private async Task ProcessDispatchQueueAsync()
    {
        await foreach (var item in _dispatchChannel.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (!await AcquireTaskSlotAsync().ConfigureAwait(false))
            {
                item.Completion.TrySetResult();
                continue;
            }

            _ = Task.Run(async () =>
            {
                try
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
                finally
                {
                    ReleaseTaskSlot();
                }
            });
        }
    }

    private int GetMaxConcurrentTasks()
    {
        return _runtime?.State.Preference.EffectiveMaxConcurrentTasks
            ?? RuntimePreference.DEFAULT_MAX_CONCURRENT_TASKS;
    }

    private async Task<bool> AcquireTaskSlotAsync()
    {
        while (true)
        {
            Task waitTask;
            lock (_workerLock)
            {
                if (_disposed)
                {
                    return false;
                }

                if (_runningTaskCount < GetMaxConcurrentTasks())
                {
                    _runningTaskCount++;
                    return true;
                }

                waitTask = _capacitySignal.Task;
            }

            await waitTask.ConfigureAwait(false);
        }
    }

    private void ReleaseTaskSlot()
    {
        lock (_workerLock)
        {
            if (_runningTaskCount > 0)
            {
                _runningTaskCount--;
            }

            PulseCapacityLocked();
        }
    }

    private void OnRuntimeChanged(object? sender, RuntimeStateChangedEventArgs args)
    {
        lock (_workerLock)
        {
            PulseCapacityLocked();
        }
    }

    private void PulseCapacityLocked()
    {
        var previous = _capacitySignal;
        _capacitySignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        previous.TrySetResult();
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

            var initialData = await _store.ReadAsync(projectStateId, project, checkout, token).ConfigureAwait(false);
            var task = initialData.Tasks.SingleOrDefault(item => item.Id == taskId);
            if (task?.IsArchived != false || task.LastControlAction is TaskControlAction.Pause or TaskControlAction.Cancel)
            {
                return;
            }

            // 1. Mandatory Validation Gate (0-token reuse when current DefinitionRevision is already validated).
            if (!TaskWorkflowStateStore.HasPassedValidationForCurrentDefinition(task))
            {
                var validation = await validateTask(root, projectStateId, project, taskId, token).ConfigureAwait(false);
                if (!validation.IsComplete)
                {
                    RaiseWorkflowChanged(projectStateId, project, taskId, "Validation", validation.Summary);
                    return;
                }

                initialData = await _store.ReadAsync(projectStateId, project, checkout, token).ConfigureAwait(false);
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
            var baseCommitSha = await TaskWorkflowDeliveryExecutor.ResolveHeadShaAsync(checkout, targetRevision, token)
                .ConfigureAwait(false);
            var inferredProfile = TaskWorkflowProfileClassifier.InferDefault(task.Current);
            var contextMap = BuildContextMap(project, task.Current.TargetBranch, baseCommitSha);
            var outputLanguage = _workspace.ResolveEffectiveOutputLanguage(project, _appearance?.State.ResolvedCulture);
            var setup = ResolveSetupObservation(project);

            var replanRound = 0;
            var reviewRound = 0;
            string? replanReviewFindings = null;
            string? replanDiffStat = null;
            string? pendingReviewFindings = null;
            string? reviewSessionId = null;
            var trackedSessions = new List<(RuntimeKind Runtime, string SessionId, string WorkingDirectory)>();

            try
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();

                    // 2. Ensure active TaskWorkflowRevision matches current DefinitionRevision.
                    var workflow = await _stateStore.EnsureActiveWorkflowRevisionAsync(
                        projectStateId, project, checkout, task, inferredProfile, token).ConfigureAwait(false);

                    // 3. Planning Stage BEFORE creating writable worktree.
                    var planningStage = workflow.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Planning);
                    if (planningStage is not null && !TaskWorkflowStateStore.IsStagePassed(planningStage))
                    {
                        (task, workflow) = await ExecutePlanningStageAsync(
                            location.Value.WorkspaceId, projectStateId, project, checkout, checkout,
                            baseCommitSha, task, workflow, planningStage, contextMap, outputLanguage,
                            replanReviewFindings, replanDiffStat, token).ConfigureAwait(false);
                        replanReviewFindings = null;
                        replanDiffStat = null;
                    }

                    var profile = workflow.Profile ?? inferredProfile;
                    var branchName = TaskWorkflowDeliveryExecutor.ResolveTaskBranchName(task, profile);

                    // 4. Post-Plan Worktree Allocation using the resolved branch name.
                    var worktree = await _worktrees.EnsureWorktreeAsync(
                        checkout, taskId, branchName, task.Current.TargetBranch, targetRevision,
                        readOnly: profile == TaskWorkflowProfile.Investigation, token).ConfigureAwait(false);
                    worktreePath = worktree.WorktreePath;

                    // 5. Open Draft PR immediately after Plan when PR delivery & remote token are available.
                    task = await _deliveryExecutor.EnsureInitialDraftPullRequestAsync(
                        projectStateId, project, checkout, task, branchName, worktree.WorktreePath,
                        worktree.BaseCommitSha, profile, token).ConfigureAwait(false);

                    // 6. Execute Slices + Deterministic Verification (with bounded slice rework on verify failure).
                    var (afterVerifyTask, afterVerifyWorkflow, verifiedOk, verificationSummary) =
                        await ExecuteSlicesAndVerificationAsync(
                            location.Value.WorkspaceId, projectStateId, project, checkout, worktree,
                            task, workflow, profile, setup, contextMap, outputLanguage, wipPatchPath,
                            pendingReviewFindings, trackedSessions, token)
                            .ConfigureAwait(false);
                    pendingReviewFindings = null;
                    task = afterVerifyTask;
                    workflow = afterVerifyWorkflow;
                    if (!verifiedOk)
                    {
                        return;
                    }

                    // 7. Independent Review Stage (optional/off by default for Investigation).
                    var reviewStage = workflow.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Review);
                    if (reviewStage is not null && !TaskWorkflowStateStore.IsStagePassed(reviewStage))
                    {
                        reviewRound++;
                        if (reviewRound > MAX_REVIEW_ROUNDS)
                        {
                            await SettleNeedsInputAsync(
                                projectStateId, project, checkout, taskId, workflow, reviewStage,
                                "Review loop budget exhausted. Owner confirmation required.", token).ConfigureAwait(false);
                            return;
                        }

                        var candidateSha = await TaskWorkflowDeliveryExecutor.ResolveHeadShaAsync(
                            worktree.WorktreePath, worktree.BaseCommitSha, token).ConfigureAwait(false);
                        var diffStat = await _worktrees.GetDiffStatAsync(worktree.WorktreePath, worktree.BaseCommitSha, token)
                            .ConfigureAwait(false);
                        var diffContent = await _worktrees.GetDiffAsync(
                            worktree.WorktreePath, worktree.BaseCommitSha, MAX_REVIEW_DIFF_CHARS, token).ConfigureAwait(false);

                        var (afterReviewWorkflow, reviewOutcome, nextReviewSessionId) = await ExecuteReviewStageAsync(
                            location.Value.WorkspaceId, projectStateId, project, checkout, worktree.WorktreePath,
                            candidateSha, task, workflow, reviewStage, profile, verificationSummary, diffStat, diffContent,
                            outputLanguage, reviewSessionId, token).ConfigureAwait(false);
                        workflow = afterReviewWorkflow;
                        if (!string.IsNullOrWhiteSpace(nextReviewSessionId))
                        {
                            reviewSessionId = nextReviewSessionId;
                            var revRuntime = reviewStage.Attempts.Count > 0 ? reviewStage.Attempts[^1].Runtime : null;
                            if (revRuntime is { } r)
                            {
                                trackedSessions.Add((r, nextReviewSessionId, worktree.WorktreePath));
                            }
                        }

                        if (reviewOutcome.Action == ReviewRouteAction.SliceRework)
                        {
                            workflow = await _stateStore.ReopenLastSliceForReworkAsync(
                                projectStateId, project, checkout, taskId, workflow, reviewOutcome.FindingsSummary, token)
                                .ConfigureAwait(false);
                            pendingReviewFindings = reviewOutcome.FindingsSummary;
                            task = await _stateStore.ReloadTaskAsync(projectStateId, project, checkout, taskId, token)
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
                            _ = await _stateStore.OpenNextWorkflowRevisionAsync(
                                projectStateId, project, checkout, taskId, task.Current.Revision, profile, token)
                                .ConfigureAwait(false);
                            task = await _stateStore.ReloadTaskAsync(projectStateId, project, checkout, taskId, token)
                                .ConfigureAwait(false);
                            continue;
                        }

                        if (reviewOutcome.Action != ReviewRouteAction.Approved)
                        {
                            return;
                        }
                    }

                    // 8. Final Delivery Stage (Harness, 0 AI tokens): created ONLY after Verification/Review passes.
                    var (withDeliveryWorkflow, deliveryStage) = await _stateStore.EnsureDeliveryStageAsync(
                        projectStateId, project, checkout, taskId, workflow.Revision, token).ConfigureAwait(false);
                    workflow = withDeliveryWorkflow;
                    if (!TaskWorkflowStateStore.IsStagePassed(deliveryStage))
                    {
                        await _deliveryExecutor.ExecuteDeliveryStageAsync(
                            projectStateId, project, checkout, worktree, task, workflow, deliveryStage, branchName, profile, token)
                            .ConfigureAwait(false);
                    }

                    return;
                }
            }
            finally
            {
                foreach (var (sessionRuntime, sessionId, sessionDir) in trackedSessions.Distinct())
                {
                    await _agents.ArchiveSessionAsync(
                        sessionRuntime, sessionId, sessionDir, null, CancellationToken.None).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            await SettleInterruptedAsync(projectStateId, project, checkout, taskId, worktreePath, wipPatchPath).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            LastError = $"{exception.GetType().Name}: {exception.Message}";
            if (_logger is not null)
            {
                LogWorkflowExecutionFailed(_logger, exception, taskId, exception.Message);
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
            string? initialFailureDigest,
            List<(RuntimeKind Runtime, string SessionId, string WorkingDirectory)> trackedSessions,
            CancellationToken cancellationToken)
    {
        var reworkRound = 0;
        var pendingFailureDigest = initialFailureDigest;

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

                if (sliceProfile == TaskWorkflowProfile.CodeTdd)
                {
                    var (afterCodeWorkflow, codeOk, codeSummary) = await _sliceExecutor.ExecuteCodeTddSliceAsync(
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
                        resumeSliceSessionId, cancellationToken).ConfigureAwait(false)
                    : await _sliceExecutor.ExecuteDocumentationSliceAsync(
                        workspaceId, projectStateId, project, checkout, worktree.WorktreePath, worktree.BaseCommitSha,
                        task, workflow, slice, implStage, targetFiles, contextMap, outputLanguage,
                        passedSummaries, pendingFailureDigest, wipSummary, wipPatchPath, sliceProfile,
                        resumeSliceSessionId, cancellationToken).ConfigureAwait(false);
                workflow = updatedWorkflow;
                pendingFailureDigest = null;

                var updatedImplStage = workflow.Slices.FirstOrDefault(s => s.Id == slice.Id)?.Stages
                    .FirstOrDefault(s => s.Id == implStage.Id);
                if (updatedImplStage is { Attempts.Count: > 0, })
                {
                    var latestSliceAttempt = updatedImplStage.Attempts[^1];
                    if (latestSliceAttempt.Runtime is { } sliceRuntime
                        && !string.IsNullOrWhiteSpace(latestSliceAttempt.SessionId))
                    {
                        trackedSessions.Add((sliceRuntime, latestSliceAttempt.SessionId, worktree.WorktreePath));
                    }
                }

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

            var candidateSha = await TaskWorkflowDeliveryExecutor.ResolveHeadShaAsync(
                worktree.WorktreePath, worktree.BaseCommitSha, cancellationToken).ConfigureAwait(false);
            if (TaskWorkflowStateStore.IsStagePassed(verificationStage)
                && string.Equals(verificationStage.Attempts[^1].CandidateRevision, candidateSha, StringComparison.OrdinalIgnoreCase))
            {
                return (task, workflow, true, verificationStage.Attempts[^1].Summary ?? "Verification passed.");
            }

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
        var (expectedRuntime, expectedModel, expectedEffort) = WorkspaceService.PreviewExecutor(roleAssignment);

        var startedAt = _time.GetUtcNow();
        workflow = await _stateStore.AppendAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, planningStage.Id,
            new TaskWorkflowAttempt(
                planningStage.Attempts.Count + 1,
                TaskWorkflowAttemptState.Running,
                TaskWorkflowActor.Agent,
                startedAt,
                null,
                baseCommitSha,
                "Planning workflow slices.",
                [],
                expectedRuntime,
                expectedModel,
                null,
                null,
                expectedEffort),
            cancellationToken).ConfigureAwait(false);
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
            permit, prompt, progress, schema, null, roleAssignment, cancellationToken).ConfigureAwait(false);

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
        var startedAt = _time.GetUtcNow();
        workflow = await _stateStore.AppendAttemptAsync(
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
        CancellationToken cancellationToken)
    {
        var roleAssignment = _workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Reviewer);
        var (expectedRuntime, expectedModel, expectedEffort) = WorkspaceService.PreviewExecutor(roleAssignment);

        workflow = await _stateStore.AppendAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, reviewStage.Id,
            new TaskWorkflowAttempt(
                reviewStage.Attempts.Count + 1,
                TaskWorkflowAttemptState.Running,
                TaskWorkflowActor.Agent,
                _time.GetUtcNow(),
                null,
                candidateSha,
                "Running independent review.",
                [],
                expectedRuntime,
                expectedModel,
                null,
                null,
                expectedEffort),
            cancellationToken).ConfigureAwait(false);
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
            archiveSessionAfterCompletion: false).ConfigureAwait(false);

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

    private string? ResolveCheckoutForSettle(in Guid projectStateId, RepositoryIdentity project, string? checkout)
    {
        if (!string.IsNullOrWhiteSpace(checkout))
        {
            return checkout;
        }

        var location = ResolveProjectLocation(project);
        return location is not null && location.Value.ProjectStateId == projectStateId
            ? location.Value.Checkout
            : null;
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

    private ProjectSetupObservation? ResolveSetupObservation(RepositoryIdentity project)
    {
        return _workspace.State.Projects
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
            && WorkspacePaths.SamePath(root, _workspace.State.Root))
        {
            return active;
        }

        var preview = await _workspace.ReadCatalogPreviewAsync(root, cancellationToken).ConfigureAwait(false);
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
        var state = _workspace.State;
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

    internal SynchronousProgress<AgentRunEvent> CreateThrottledProgress(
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

            var now = _time.GetUtcNow();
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

    private void RaiseStateChanged(
        Guid projectStateId, RepositoryIdentity project, int taskId, string? stageTitle, string? message)
    {
        RaiseWorkflowChanged(projectStateId, project, taskId, stageTitle, message, TaskWorkflowChangeKind.StateChanged);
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
        if (_activity is null)
        {
            return;
        }

        var target = AgentActivityPublisher.CreateTarget(_workspace.State, project, projectStateId, ProjectObjectKind.Task, task.Id);
        await AgentActivityPublisher.TryPublishAsync(
            _activity, role, eventKind, attention, target, _time,
            subjectTitle: task.Current.Title, detail: detail, cancellationToken: cancellationToken).ConfigureAwait(false);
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
}