// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowExecutionCoordinator.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Threading.Channels;

using DevAgents.Agents;
using DevAgents.Agents.Planning;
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

    private const int MAX_INTEGRATION_REWORK_ROUNDS = 2;

    private const int MAX_REVIEW_DIFF_CHARS = 24_000;

    private static readonly TimeSpan _liveProgressThrottle = TimeSpan.FromMilliseconds(300);

    private readonly WorkspaceService _workspace;

    private readonly ITaskRepository _store;

    private readonly IAgentExecutionGateway _agents;

    private readonly ITaskWorktreeManager _worktrees;

    private readonly TaskWorkflowVerificationExecutor _verification;

    private readonly TimeProvider _time;

    private readonly IAppearanceService? _appearance;

    private readonly ILogger<TaskWorkflowExecutionCoordinator>? _logger;

    private readonly IAgentActivityService? _activity;

    private readonly TaskWorkflowStateStore _stateStore;

    private readonly TargetBranchDeliveryCoordinator _gatekeeper;

    private readonly TaskWorkflowDeliveryExecutor _deliveryExecutor;

    private readonly TaskWorkflowSliceExecutor _sliceExecutor;

    private readonly ITaskDeliveryArtifactStore? _artifactStore;

    private readonly RuntimeService? _runtime;

    private readonly ConcurrentDictionary<(Guid ProjectStateId, int TaskId), ActiveExecution> _active = [];

    private readonly ConcurrentDictionary<(Guid ProjectStateId, string Checkout), byte> _reconciledProjects = [];

    private readonly Channel<WorkflowDispatchItem> _dispatchChannel = Channel.CreateUnbounded<WorkflowDispatchItem>(
        new UnboundedChannelOptions() { SingleReader = true, SingleWriter = false, });

    private readonly Lock _workerLock = new();

    private readonly DynamicConcurrencyGate _taskGate;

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
        RuntimeService? runtime = null,
        TimeSpan? deliveryCheckPollInterval = null,
        TimeSpan? deliveryMaxCiGateWait = null,
        ITaskDeliveryArtifactStore? artifactStore = null)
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
        _time = time;
        _appearance = appearance;
        _logger = logger;
        _activity = activity;
        _runtime = runtime;
        _artifactStore = artifactStore;
        _taskGate = new(GetMaxConcurrentTasks);
        if (_runtime is not null)
        {
            _runtime.Changed += OnRuntimeChanged;
        }

        _stateStore = new(store, time, agents, RaiseStateChanged, (handle, running) =>
        {
            if (!_active.TryGetValue((handle.ProjectStateId, handle.TaskId), out var execution))
            {
                return;
            }

            execution.Attempt = running ? handle : null;
        });
        _verification = new(verifier, _stateStore, RaiseStateChanged);
        _gatekeeper = new(
            workspace, worktrees, verifier, deliveryPublisher, _stateStore, time, logger,
            RaiseStateChanged, PublishActivityAsync, deliveryCheckPollInterval, deliveryMaxCiGateWait, artifactStore);
        _deliveryExecutor = new(
            workspace, worktrees, deliveryPublisher, _stateStore, _gatekeeper, time, logger);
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

    public bool IsExecuting(in Guid projectStateId, int taskId)
    {
        return _active.TryGetValue((projectStateId, taskId), out var entry) && entry.Executing;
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

        var entry = new ActiveExecution();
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
            new WorkflowDispatchItem(key, root, projectStateId, project, taskId, validateTask, entry)))
        {
            _active.TryRemove(key, out _);
            entry.Dispose();
        }
        else if (_logger?.IsEnabled(LogLevel.Information) == true)
        {
            var projectName = project.ToString();
            LogTaskEnqueued(_logger, taskId, projectName);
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

        if (_logger?.IsEnabled(LogLevel.Information) == true)
        {
            var projectName = project.ToString();
            LogReconcilingOrphanedRuns(_logger, projectName);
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

        if (_logger is not null)
        {
            LogTaskControlRequested(_logger, "Pause", taskId);
        }

        await StopExecutionAsync(key, entry, cancellationToken).ConfigureAwait(false);
        if (entry.InterruptionError is null)
        {
            return;
        }

        throw new InvalidOperationException(entry.InterruptionError);
    }

#pragma warning disable RCS1231 // Async method cannot take an in parameter.
    public async Task CancelAsync(
        Guid projectStateId, RepositoryIdentity project, string checkout, int taskId, string? branchName,
        CancellationToken cancellationToken)
#pragma warning restore RCS1231
    {
        if (_logger is not null)
        {
            LogTaskControlRequested(_logger, "Cancel", taskId);
        }

        var key = (projectStateId, taskId);
        if (_active.TryGetValue(key, out var entry))
        {
            await StopExecutionAsync(key, entry, cancellationToken).ConfigureAwait(false);
        }

        await _deliveryExecutor.CleanupCancelledTaskDeliveryAsync(
            projectStateId, project, checkout, taskId, branchName, _store, ReleaseRetainedDeveloperAsync, cancellationToken)
            .ConfigureAwait(false);
    }

    private Task ReleaseRetainedDeveloperAsync(PreparedTask task)
    {
        // Approval may outlive the running coordinator. Close the retained thread before removing its worktree.
        if (task.DeliveryApprovalRequired == true && task.Delivery is { WorktreePath: { } path, } delivery
            && delivery.ApprovalDefinitionRevision == task.Current.Revision
            && task.WorkflowRevisions?.LastOrDefault(item => item.DefinitionRevision == task.Current.Revision) is { } workflow
            && LastDeveloperSession(workflow, path) is { } session)
        {
            return _agents.ArchiveSessionsAsync([session,], CancellationToken.None);
        }

        return Task.CompletedTask;
    }

#pragma warning disable RCS1231 // Async method cannot take an in parameter.
    public async Task ReconcileOpenPullRequestsAsync(
        Guid projectStateId, RepositoryIdentity project, string checkout, CancellationToken cancellationToken)
#pragma warning restore RCS1231
    {
        await _deliveryExecutor.ReconcileOpenPullRequestsAsync(
            projectStateId, project, checkout, _store,
            taskId => _active.ContainsKey((projectStateId, taskId)),
            cancellationToken).ConfigureAwait(false);
        await SweepDeliveryArtifactsBestEffortAsync(projectStateId, project, checkout, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task SweepDeliveryArtifactsBestEffortAsync(
        Guid projectStateId, RepositoryIdentity project, string checkout, CancellationToken cancellationToken)
    {
        if (_artifactStore is null || string.IsNullOrWhiteSpace(checkout))
        {
            return;
        }

        try
        {
            var data = await _store.ReadAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
            var retentionHours = _workspace.ResolveEffectiveDeliveryArtifactRetentionHours(project);
            var reviewAction = _workspace.ResolveEffectiveDeliveryReviewCleanupAction(project);
            var quotaMegabytes = _workspace.ResolveEffectiveDeliveryArtifactQuotaMegabytes(project);
            var updated = await _artifactStore.SweepAsync(
                checkout, data.Tasks, retentionHours, reviewAction, quotaMegabytes, cancellationToken)
                .ConfigureAwait(false);
            foreach (var (taskId, summary) in updated)
            {
                var task = data.Tasks.FirstOrDefault(t => t.Id == taskId);
                if (task?.Delivery is null)
                {
                    continue;
                }

                _ = await _stateStore.SaveDeliveryRecordAsync(
                    projectStateId, project, checkout, taskId, task.Delivery with { Artifacts = summary, }, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            // Best-effort background sweep; ignore transient I/O errors.
        }
    }

#pragma warning disable RCS1231 // Async method cannot take an in parameter.
    public async Task WaitForIdleAsync(Guid projectStateId, int taskId, CancellationToken cancellationToken)
#pragma warning restore RCS1231
    {
        if (!_active.TryGetValue((projectStateId, taskId), out var entry))
        {
            return;
        }

        await entry.Completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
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
            _taskGate.Close();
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

    private async Task StopExecutionAsync((Guid ProjectStateId, int TaskId) key, ActiveExecution entry, CancellationToken cancellationToken)
    {
        // A queued command can finish immediately. The reader skips its stale channel item even after a new Start.
        if (entry.TryClaim())
        {
            CompleteExecution(key, entry);
            return;
        }

        await entry.Cancellation.CancelAsync().ConfigureAwait(false);
        await entry.Completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private void CompleteExecution((Guid ProjectStateId, int TaskId) key, ActiveExecution entry)
    {
        _active.TryRemove(new KeyValuePair<(Guid, int), ActiveExecution>(key, entry));
        entry.Completion.TrySetResult();
        entry.Dispose();
    }

    private async Task ProcessDispatchQueueAsync()
    {
        await foreach (var item in _dispatchChannel.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (!await _taskGate.AcquireAsync().ConfigureAwait(false))
            {
                if (item.Entry.TryClaim())
                {
                    CompleteExecution(item.Key, item.Entry);
                }

                continue;
            }

            if (!item.Entry.TryClaim())
            {
                _taskGate.Release();
                continue;
            }

            _ = Task.Run(async () =>
            {
                using var scope = _logger?.BeginScope($"Task:&{item.TaskId}");
                try
                {
                    using var queueObservation = new AgentQueueObservation(waiting =>
                    {
                        item.Entry.Executing = !waiting;
                        RaiseWorkflowChanged(item.ProjectStateId, item.Project, item.TaskId);
                    });
                    await RunTaskLoopAsync(
                        item.Key,
                        item.Root,
                        item.ProjectStateId,
                        item.Project,
                        item.TaskId,
                        item.ValidateTask,
                        item.Entry).ConfigureAwait(false);
                }
                finally
                {
                    if (item.Entry.HoldsSlot)
                    {
                        _taskGate.Release();
                    }
                }
            });
        }
    }

    private int GetMaxConcurrentTasks()
    {
        return _runtime?.State.Preference.EffectiveMaxConcurrentTasks
            ?? RuntimePreference.DEFAULT_MAX_CONCURRENT_TASKS;
    }

    private void OnRuntimeChanged(object? sender, RuntimeStateChangedEventArgs args)
    {
        _taskGate.NotifyLimitChanged();
    }

    private async Task<TaskValidationResult> ValidateForDispatchAsync(string root, Guid projectStateId,
        RepositoryIdentity project, string checkout, PreparedTask task, TaskValidationHandler validateTask,
        ActiveExecution entry, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                try
                {
                    if (task.Current.Sources.Count > 0)
                    {
                        ReleaseSlot();
                    }

                    return await validateTask(root, projectStateId, project, task, EnterExecutionAsync, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception exception) when (ReadRetry.IsTransient(exception) && !cancellationToken.IsCancellationRequested)
                {
                    ReleaseSlot();
                    var current = await _store.FindTaskAsync(projectStateId, project, checkout, task.Id, cancellationToken)
                        .ConfigureAwait(false);

                    // Validation may already have run an agent and committed its attempt. Never replay it as a read.
                    if (current is null || current.WorkflowRevisions?.Count != task.WorkflowRevisions?.Count
                        || current.ControlHistory?[^1] != task.ControlHistory?[^1])
                    {
                        throw;
                    }

                    var delay = (exception as ProviderReadException)?.RetryAt - _time.GetUtcNow();
                    await Task.Delay(delay is { TotalSeconds: > 0, } retry ? retry : TimeSpan.FromSeconds(30),
                        _time, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or WorkflowAttemptException)
            && !cancellationToken.IsCancellationRequested)
        {
            var claim = await _store.BeginUnitOfWorkAsync(projectStateId, project, checkout, CancellationToken.None)
                .ConfigureAwait(false);
            await using var lifetime = claim.ConfigureAwait(false);
            await TaskWorkflowStateStore.RecordStartupStopAsync(claim, task, _time.GetUtcNow(), exception)
                .ConfigureAwait(false);
            throw;
        }

        async Task EnterExecutionAsync()
        {
            if (!entry.HoldsSlot)
            {
                entry.HoldsSlot = await _taskGate.AcquireAsync(cancellationToken).ConfigureAwait(false);
                if (!entry.HoldsSlot)
                {
                    throw new OperationCanceledException(cancellationToken);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            AgentQueueObservation.Report(false);
        }

        void ReleaseSlot()
        {
            AgentQueueObservation.Report(true);
            if (!entry.HoldsSlot)
            {
                return;
            }

            entry.HoldsSlot = false;
            _taskGate.Release();
        }
    }

    private async Task RunTaskLoopAsync(
        (Guid ProjectStateId, int TaskId) key,
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        int taskId,
        TaskValidationHandler validateTask,
        ActiveExecution entry)
    {
        TaskWorktreeHandle? activeWorktree = null;
        string? checkout = null;
        int? definitionRevision = null;
        var cts = entry.Cancellation;
        try
        {
            var token = cts.Token;
            token.ThrowIfCancellationRequested();
            var owner = await _workspace.ReadCatalogStateAsync(root, token).ConfigureAwait(false);
            var registration = owner.Projects.Select(item => item.Registration)
                .FirstOrDefault(item => item.Identity == project && item.ProjectStateId == projectStateId);
            if (registration is null)
            {
                return;
            }

            var workspaceId = owner.Manifest?.WorkspaceId ?? projectStateId;
            checkout = WorkspacePaths.Resolve(root, registration.CheckoutPath);

            var task = await _stateStore.LoadForDispatchAsync(projectStateId, project, checkout, taskId, token).ConfigureAwait(false);
            if (task?.IsArchived != false || task.LastControlAction is TaskControlAction.Pause or TaskControlAction.Cancel)
            {
                return;
            }

            if (task.Delivery?.DeliveryPhase == TaskDeliveryPhases.AWAITING_APPROVAL
                && task.Delivery.ApprovalDefinitionRevision == task.Current.Revision)
            {
                return;
            }

            // 1. Mandatory Validation Gate (0-token reuse when current DefinitionRevision is already validated).
            if (task.Current.Sources.Count > 0 || task.Current.Prerequisites.Count > 0
                || !TaskWorkflowStateStore.HasPassedValidationForCurrentDefinition(task))
            {
                var validation = await ValidateForDispatchAsync(root, projectStateId, project, checkout, task, validateTask, entry, token)
                    .ConfigureAwait(false);
                if (!validation.IsComplete)
                {
                    return;
                }

                task = await _store.FindTaskAsync(projectStateId, project, checkout, taskId, token).ConfigureAwait(false);
                if (task?.IsArchived != false || task.LastControlAction is TaskControlAction.Pause or TaskControlAction.Cancel)
                {
                    return;
                }
            }

            AgentQueueObservation.Report(false);
            definitionRevision = task.Current.Revision;
            var targetRevision = string.IsNullOrWhiteSpace(task.Current.PlanningRevision)
                || task.Current.PlanningRevision == "manual-draft"
                ? task.Current.TargetBranch
                : task.Current.PlanningRevision;

            // Bind fresh work to its verified branch head, never to an unrelated checkout HEAD.
            var verifiedBase = task.Current.Sources.Count == 0 ? null
                : task.Delivery?.BaseCommitSha ?? TaskWorkflowStateStore.LatestValidation(task)?.CandidateRevision;
            targetRevision = verifiedBase ?? targetRevision;
            var baseCommitSha = verifiedBase ?? await _worktrees.ResolveHeadShaAsync(checkout, targetRevision, token)
                .ConfigureAwait(false);

            var inferredProfile = TaskWorkflowProfileClassifier.InferDefault(task.Current);

            // An active project preview may still be loading or refer to a different branch or workspace.
            var setup = await _workspace.InspectTaskSetupAsync(checkout, registration, task.Current.TargetBranch, baseCommitSha, token)
                .ConfigureAwait(false);
            var contextMap = ProjectContextMapBuilder.BuildPromptContext(setup, ProjectContextRole.Planner, hasReadTools: true);
            contextMap += await SourceContextAsync(projectStateId, project, checkout, task, token).ConfigureAwait(false);
            var outputLanguage = _workspace.ResolveEffectiveOutputLanguage(project, _appearance?.State.ResolvedCulture);

            var replanRound = 0;
            var reviewRound = 0;
            var integrationReworkRound = 0;
            string? replanReviewFindings = null;
            string? replanDiffStat = null;
            string? pendingReviewFindings = null;
            string? ownerGuidance = null;
            string? reviewSessionId = null;
            var sessionScope = new AgentSessionArchiveScope(_agents);
            await using (sessionScope.ConfigureAwait(false))
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();

                    // 2. Ensure active TaskWorkflowRevision matches current DefinitionRevision.
                    var workflow = await _stateStore.EnsureActiveWorkflowRevisionAsync(
                        projectStateId, project, checkout, task, inferredProfile, token).ConfigureAwait(false);

                    var (guidanceStageKind, extractedGuidance) = ExtractPendingHumanGuidance(workflow);
                    if (!string.IsNullOrWhiteSpace(extractedGuidance))
                    {
                        var formattedGuidance = $"## Owner Decision / Guidance (Must Follow)\n{extractedGuidance}";
                        ownerGuidance = formattedGuidance;
                        if (guidanceStageKind == TaskWorkflowStageKind.Planning)
                        {
                            replanReviewFindings ??= formattedGuidance;
                        }
                        else if (guidanceStageKind == TaskWorkflowStageKind.Review && workflow.Slices.Count > 0)
                        {
                            workflow = await _stateStore.ReopenLastSliceForReworkAsync(
                                projectStateId, project, checkout, taskId, workflow, formattedGuidance, token)
                                .ConfigureAwait(false);
                            pendingReviewFindings ??= formattedGuidance;
                        }
                        else
                        {
                            pendingReviewFindings ??= formattedGuidance;
                        }
                    }

                    // 3. Planning Stage BEFORE creating writable worktree.
                    var planningStage = workflow.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Planning);
                    if (planningStage is not null && !TaskWorkflowStateStore.IsStagePassed(planningStage))
                    {
                        var planningCheckout = verifiedBase is null ? null
                            : await _workspace.OpenPlanningCheckoutAsync(checkout, baseCommitSha, token).ConfigureAwait(false);
                        await using var checkoutLifetime = ((IAsyncDisposable?)planningCheckout ?? Stream.Null).ConfigureAwait(false);
                        var planned = await ExecutePlanningStageAsync(
                            workspaceId, projectStateId, project, checkout, planningCheckout?.Directory ?? checkout,
                            baseCommitSha, task, workflow, planningStage, contextMap, outputLanguage,
                            replanReviewFindings, replanDiffStat, token).ConfigureAwait(false);
                        if (planned is null)
                        {
                            return;
                        }

                        (task, workflow) = planned.Value;
                        replanReviewFindings = null;
                        replanDiffStat = null;
                    }

                    var profile = workflow.Profile ?? inferredProfile;
                    var rawBranchName = TaskWorkflowDeliveryExecutor.ResolveTaskBranchName(task, profile);
                    var projectSnapshot = await _store.ReadAsync(projectStateId, project, checkout, token).ConfigureAwait(false);
                    var branchName = TaskWorkflowDeliveryExecutor.EnsureExclusiveBranchName(
                        rawBranchName, taskId, projectSnapshot.Tasks);

                    // 4. Verify the recorded worktree before inspecting interrupted work.
                    var storedTask = projectSnapshot.Tasks.Single(item => item.Id == taskId);
                    var resuming = HasInterruptedWork(storedTask, branchName);
                    if (resuming && storedTask.Delivery is null)
                    {
                        throw new InvalidOperationException(
                            "Locate the interrupted worktree and restore its delivery record before resuming.");
                    }

                    var worktree = await _worktrees.EnsureWorktreeAsync(
                        checkout, taskId, branchName, task.Current.TargetBranch, targetRevision,
                        readOnly: profile == TaskWorkflowProfile.Investigation, token, storedTask.Delivery).ConfigureAwait(false);
                    activeWorktree = worktree;

                    // The approval wait can span coordinator restarts. Reclaim cleanup of the retained developer only.
                    if (task.DeliveryApprovalRequired == true && task.Delivery?.ApprovalDefinitionRevision == task.Current.Revision
                        && task.Delivery.WorktreePath == worktree.WorktreePath
                        && LastDeveloperSession(workflow, worktree.WorktreePath) is { } retained)
                    {
                        sessionScope.Track(retained.Runtime, retained.SessionId, retained.WorkingDirectory, retained.ProfileDirectory);
                    }

                    var sliceContext = contextMap;
                    if (resuming)
                    {
                        var snapshot = await _worktrees.InspectWipAsync(worktree, token).ConfigureAwait(false);
                        if (snapshot.HasConflicts)
                        {
                            throw new InvalidOperationException($"Resolve unmerged entries in {snapshot.WorktreePath} before resuming.");
                        }

                        sliceContext += "\n\n## Resumed Interrupted Work Summary\n"
                            + $"Git status reported {snapshot.StatusEntryCount} entries. "
                            + "Inspect staged and unstaged changes and untracked files before editing. Preserve existing work.";
                    }
                    else
                    {
                        // An initial draft commit would also commit and push the interrupted writer's staged files.
                        task = await _deliveryExecutor.EnsureInitialDraftPullRequestAsync(
                            projectStateId, project, checkout, task, branchName, worktree.WorktreePath,
                            worktree.BaseCommitSha, profile, token).ConfigureAwait(false);
                    }

                    // 6. Execute Slices + Deterministic Verification (with bounded slice rework on verify failure).
                    var (afterVerifyTask, afterVerifyWorkflow, verifiedOk, verificationSummary) =
                        await ExecuteSlicesAndVerificationAsync(
                            workspaceId, projectStateId, project, checkout, worktree,
                            task, workflow, profile, setup, sliceContext, outputLanguage,
                            pendingReviewFindings, sessionScope, token)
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
                    var candidateSha = await _worktrees.ResolveHeadShaAsync(
                        worktree.WorktreePath, worktree.BaseCommitSha, token).ConfigureAwait(false);
                    if (reviewStage is not null && (!TaskWorkflowStateStore.IsStagePassed(reviewStage)
                        || (task.DeliveryApprovalRequired == true && reviewStage.Attempts[^1].CandidateRevision != candidateSha)))
                    {
                        reviewRound++;
                        if (reviewRound > MAX_REVIEW_ROUNDS)
                        {
                            await _stateStore.SettleNeedsInputAsync(
                                projectStateId, project, checkout, taskId, workflow, reviewStage,
                                "Review loop budget exhausted. Owner confirmation required.", token).ConfigureAwait(false);
                            return;
                        }

                        var diffStat = await _worktrees.GetDiffStatAsync(worktree.WorktreePath, worktree.BaseCommitSha, token)
                            .ConfigureAwait(false);
                        var diffContent = await _worktrees.GetDiffAsync(
                            worktree.WorktreePath, worktree.BaseCommitSha, MAX_REVIEW_DIFF_CHARS, token).ConfigureAwait(false);

                        var (afterReviewWorkflow, reviewOutcome, nextReviewSessionId) = await ExecuteReviewStageAsync(
                            workspaceId, projectStateId, project, checkout, worktree.WorktreePath,
                            candidateSha, task, workflow, reviewStage, profile, verificationSummary, diffStat, diffContent,
                            outputLanguage, reviewSessionId, sessionScope, token).ConfigureAwait(false);
                        workflow = afterReviewWorkflow;
                        if (!string.IsNullOrWhiteSpace(nextReviewSessionId))
                        {
                            reviewSessionId = nextReviewSessionId;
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
                                await _stateStore.SettleNeedsInputAsync(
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

                    // 8. Final Delivery via Unified Branch Gatekeeper (0 AI tokens on clean fast-path/rebase).
                    if (!task.IsDone)
                    {
                        var integration = await _deliveryExecutor.ExecuteDeliveryAsync(
                            projectStateId, project, checkout, worktree, task, workflow,
                            branchName, profile, setup, WorkflowPaths(task, workflow), token)
                            .ConfigureAwait(false);
                        if (integration.AwaitingOwner && LastDeveloperSession(workflow, worktree.WorktreePath) is { } developer)
                        {
                            sessionScope.KeepForResume(developer);
                        }

                        if (!integration.BounceBackConflict)
                        {
                            await SweepDeliveryArtifactsBestEffortAsync(projectStateId, project, checkout, token)
                                .ConfigureAwait(false);
                            await DispatchDependentsAsync(root, projectStateId, project, checkout, taskId, validateTask, token)
                                .ConfigureAwait(false);
                        }

                        if (integration.BounceBackConflict)
                        {
                            task = await _stateStore.ReloadTaskAsync(projectStateId, project, checkout, taskId, token)
                                .ConfigureAwait(false);
                            integrationReworkRound++;
                            if (integrationReworkRound > MAX_INTEGRATION_REWORK_ROUNDS)
                            {
                                const string budgetMsg = "Integration conflict rework budget exhausted. Owner judgment required.";
                                var fallbackStage = (workflow.Stages.Count > 0 ? workflow.Stages[^1] : null)
                                    ?? (workflow.Slices.Count > 0 && workflow.Slices[^1].Stages.Count > 0
                                        ? workflow.Slices[^1].Stages[^1]
                                        : null);
                                if (fallbackStage is not null)
                                {
                                    await _stateStore.SettleNeedsInputAsync(
                                        projectStateId, project, checkout, taskId, workflow, fallbackStage,
                                        budgetMsg, token).ConfigureAwait(false);
                                }

                                if (task.Delivery is { } existingDelivery)
                                {
                                    _ = await _stateStore.SaveDeliveryRecordAsync(
                                        projectStateId, project, checkout, task.Id,
                                        existingDelivery with
                                        {
                                            DeliveryPhase = TaskDeliveryPhases.FUNCTIONAL_CONFLICT_ESCALATED,
                                            StatusMessage = budgetMsg,
                                            UpdatedAt = _time.GetUtcNow(),
                                        },
                                        token).ConfigureAwait(false);
                                }

                                return;
                            }

                            var resolved = await HandleIntegrationConflictBounceBackAsync(
                                workspaceId, projectStateId, project, checkout, worktree,
                                task, workflow, profile, setup, contextMap, outputLanguage,
                                integration, integrationReworkRound, sessionScope, ownerGuidance, token)
                                .ConfigureAwait(false);
                            ownerGuidance = null;
                            if (resolved)
                            {
                                task = await _stateStore.ReloadTaskAsync(projectStateId, project, checkout, taskId, token)
                                    .ConfigureAwait(false);
                                baseCommitSha = integration.NewTargetSha ?? baseCommitSha;
                                targetRevision = baseCommitSha;
                                continue;
                            }
                        }
                    }

                    return;
                }
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            entry.InterruptionError = await SettleInterruptedAsync(
                projectStateId, project, checkout, taskId, activeWorktree, entry.Attempt)
                .ConfigureAwait(false);
        }
        catch (WorkflowAttemptException ex) when (ex.OwnerCancelled && entry.Attempt is not null && checkout is not null)
        {
            await SettleAttemptAsync(entry.Attempt, checkout, TaskWorkflowAttemptState.Interrupted, ex.Message)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            LastError = $"{exception.GetType().Name}: {exception.Message}";
            if (_logger is not null)
            {
                LogWorkflowExecutionFailed(_logger, exception, taskId, exception.Message);
            }

            if (exception is not WorkflowAttemptException && checkout is not null && definitionRevision is { } revision)
            {
                if (entry.Attempt is { } attempt)
                {
                    await SettleAttemptAsync(attempt, checkout, TaskWorkflowAttemptState.Failed, exception.Message)
                        .ConfigureAwait(false);
                }
                else
                {
                    await _stateStore.RecordExecutionFailureAsync(projectStateId, project, checkout, taskId, revision,
                        exception.Message).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            CompleteExecution(key, entry);
            RaiseWorkflowChanged(projectStateId, project, taskId);
        }
    }

    private async Task DispatchDependentsAsync(string root, Guid projectStateId, RepositoryIdentity project, string checkout,
        int taskId, TaskValidationHandler validateTask, CancellationToken cancellationToken)
    {
        var data = await _store.ReadAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        foreach (var dependent in data.Tasks.Where(item => item.Current.Prerequisites.Any(link => link.TaskId == taskId)
            && TaskPreparationService.IsPendingStart(item, data.Tasks)).OrderBy(item => item.QueueOrder))
        {
            await StartOrResumeAsync(root, projectStateId, project, dependent.Id, validateTask, cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool HasInterruptedWork(PreparedTask task, string branchName)
    {
        if (task.WorkflowRevisions is not { Count: > 0, } revisions)
        {
            return false;
        }

        // A definition edit opens a new revision but can still target the very same interrupted worktree.
        var sameTree = task.Delivery?.BranchName == branchName;

        // A superseded revision can retain Running after a failed pause. Only a passed checkpoint releases protection.
        return revisions.Any(revision => (sameTree || revision == revisions[^1])
            && revision.Slices.SelectMany(slice => slice.Stages).Any(stage =>
                stage.Attempts.LastOrDefault(attempt => attempt.State is TaskWorkflowAttemptState.Interrupted
                    or TaskWorkflowAttemptState.Running or TaskWorkflowAttemptState.Passed)
                    is { State: not TaskWorkflowAttemptState.Passed, }));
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

    private static (TaskWorkflowStageKind? StageKind, string? Guidance) ExtractPendingHumanGuidance(
        TaskWorkflowRevision workflow)
    {
        var hit = workflow.Stages
            .Concat(workflow.Slices.SelectMany(slice => slice.Stages))
            .Where(stage => stage.Attempts.Count > 0 && stage.Attempts[^1].Actor == TaskWorkflowActor.Human)
            .OrderByDescending(stage => stage.Attempts[^1].FinishedAt ?? stage.Attempts[^1].StartedAt)
            .FirstOrDefault();
        if (hit is null)
        {
            return (null, null);
        }

        if (hit.Kind == TaskWorkflowStageKind.Planning)
        {
            var decisions = hit.Attempts.Zip(hit.Attempts.Skip(1))
                .Where(pair => pair.First.State == TaskWorkflowAttemptState.NeedsInput && pair.Second.Actor == TaskWorkflowActor.Human
                    && !pair.First.Evidence.Any(item => item.RequiresExplicitRetry))
                .Select(pair => $"Planner question: {pair.First.Summary}\nOwner answer: {pair.Second.Summary}").ToArray();
            if (decisions.Length > 0)
            {
                return (hit.Kind, string.Join("\n", decisions));
            }
        }

        if (hit.Attempts.Count > 1 && hit.Attempts[^2].Evidence.Any(item => item.RequiresExplicitRetry))
        {
            return (null, null);
        }

        var summary = hit.Attempts[^1].Summary?.Trim();
        return string.IsNullOrWhiteSpace(summary) ? (null, null) : (hit.Kind, summary);
    }

    private static string[] WorkflowPaths(PreparedTask task, TaskWorkflowRevision workflow)
    {
        return ResolveTargetFiles(task.Current.Scope, workflow.Slices.SelectMany(slice => slice.TargetFiles ?? []));
    }

    internal static string[] ResolveTargetFiles(IReadOnlyList<string> scope, IEnumerable<string> planned)
    {
        var explicitPaths = ExtractScopePaths(scope);
        return explicitPaths.Length > 0 ? explicitPaths : planned.Distinct(StringComparer.Ordinal).ToArray();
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

    private async Task<string> SourceContextAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        PreparedTask task, CancellationToken cancellationToken)
    {
        if (task.Current.Sources.Count == 0)
        {
            return "";
        }

        var data = await _store.ReadAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        return data.SourceContext(task);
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
        if (_logger is not null && !string.IsNullOrWhiteSpace(stageTitle))
        {
            LogWorkflowStageTransition(_logger, taskId, stageTitle, message ?? "");
        }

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

    private sealed record WorkflowDispatchItem(
        (Guid ProjectStateId, int TaskId) Key,
        string Root,
        Guid ProjectStateId,
        RepositoryIdentity Project,
        int TaskId,
        TaskValidationHandler ValidateTask,
        ActiveExecution Entry);

    private sealed class ActiveExecution : IDisposable
    {
        private int _claimed;

        public CancellationTokenSource Cancellation { get; } = new();

        public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool TryClaim()
        {
            return Interlocked.Exchange(ref _claimed, 1) == 0;
        }

        public bool HoldsSlot { get; set; } = true;

        private int _executing;

        public bool Executing
        {
            get
            {
                return Volatile.Read(ref _executing) != 0;
            }

            set
            {
                Volatile.Write(ref _executing, value ? 1 : 0);
            }
        }

        public string? InterruptionError { get; set; }

        public WorkflowAttemptHandle? Attempt { get; set; }

        public void Dispose()
        {
            Cancellation.Dispose();
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Task &{TaskId} enqueued for workflow execution ({Project}).")]
    private static partial void LogTaskEnqueued(ILogger logger, int taskId, string project);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reconciling orphaned workflow runs for {Project}.")]
    private static partial void LogReconcilingOrphanedRuns(ILogger logger, string project);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Action} requested for Task &{TaskId}.")]
    private static partial void LogTaskControlRequested(ILogger logger, string action, int taskId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Task &{TaskId} [{StageTitle}]: {Message}")]
    private static partial void LogWorkflowStageTransition(ILogger logger, int taskId, string stageTitle, string message);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Task &{TaskId} workflow execution failed: {Message}")]
    private static partial void LogWorkflowExecutionFailed(ILogger logger, Exception exception, int taskId, string message);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to inspect worktree for interrupted Task &{TaskId}.")]
    private static partial void LogWipInspectionFailed(ILogger logger, Exception exception, int taskId);
}