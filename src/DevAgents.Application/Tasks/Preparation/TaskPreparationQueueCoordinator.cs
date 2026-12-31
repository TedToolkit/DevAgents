// -----------------------------------------------------------------------
// <copyright file="TaskPreparationQueueCoordinator.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.BulkActions;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

using Microsoft.Extensions.Logging;

namespace DevAgents.Application.Tasks;

internal sealed partial class TaskPreparationQueueCoordinator(
    TimeProvider time,
    ILogger? logger,
    Func<string?, Guid?, RepositoryIdentity, IReadOnlyList<TaskIssueSelection>, bool, TaskPreparationGranularity,
        Action<PreparationStage>, BulkIssueGroup?, CancellationToken, Task<IReadOnlyList<TaskPreparation>>> executeAsync,
    Func<string?, Guid?, RepositoryIdentity, string, int, string?, Task> publishQueueExitAsync)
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

    public Guid Enqueue(
        string? root,
        Guid? projectStateId,
        RepositoryIdentity project,
        string projectName,
        IReadOnlyList<TaskIssueSelection> selection,
        bool queue,
        TaskPreparationGranularity granularity,
        BulkIssueGroup? bulk = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentOutOfRangeException.ThrowIfZero(selection.Count);
        var name = string.IsNullOrWhiteSpace(projectName) ? $"#{project.RepositoryId}" : projectName;
        PreparationQueueSnapshot snapshot;
        bool startWorker;
        Guid requestId;
        lock (_queueGate)
        {
            var outstanding = _queuedEntries.Where(item => item.Project == project && item.ProjectStateId == projectStateId)
                .ToArray();
            var distinct = selection.Distinct().ToArray();
            var pending = distinct.Where(source => !outstanding.Any(item => item.Sources.Contains(source))).ToArray();
            if (granularity == TaskPreparationGranularity.MergeIntoOne && pending.Length != distinct.Length)
            {
                throw new InvalidOperationException("Cannot merge while a selected Issue is being prepared. Wait for it to finish.");
            }

            if (bulk is not null)
            {
                foreach (var source in distinct.Except(pending))
                {
                    bulk.Skipped[source.IssueId] = BulkReason.PREPARING;
                }
            }

            if (pending.Length == 0)
            {
                bulk?.Completion.TrySetResult([]);
                return outstanding.Last(item => item.Sources.Any(selection.Contains)).RequestId;
            }

            // Granularity controls the proposed Tasks. The planner needs the whole selection to assign coverage.
            requestId = Guid.NewGuid();
            _queuedEntries.Add(new(requestId, root, projectStateId, project, name,
                pending, queue, granularity, time.GetUtcNow())
            { Bulk = bulk, });
            startWorker = !_queueWorkerActive;
            _queueWorkerActive = true;
            snapshot = BuildQueueSnapshotLocked();
        }

        PreparationQueueChanged?.Invoke(this, new(snapshot));
        if (logger is not null)
        {
            LogPrepareEnqueued(logger, requestId, name, selection.Count, queue, granularity);
        }

        if (startWorker)
        {
            _ = ProcessQueueAsync();
        }

        return requestId;
    }

    public bool Cancel(in Guid requestId)
    {
        var id = requestId;
        PreparationQueueSnapshot? snapshot = null;
        QueuedPreparationEntry? target;
        lock (_queueGate)
        {
            target = _queuedEntries.FirstOrDefault(item => item.RequestId == id);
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
        target.Bulk?.Completion.TrySetCanceled();
        _ = publishQueueExitAsync(target.Root, target.ProjectStateId, target.Project, target.ProjectName, target.Sources.Count, null);
        return true;
    }

    public void ClearRecentOutcomes()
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

    private async Task ProcessQueueAsync()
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
                        return;
                    }

                    next.IsRunning = true;
                    next.Stage = PreparationStage.CheckingIssues;
                    next.StartedAt = time.GetUtcNow();
                    snapshot = BuildQueueSnapshotLocked();
                }

                PreparationQueueChanged?.Invoke(this, new(snapshot));
                PreparationQueueOutcome? outcome = null;
                IReadOnlyList<TaskPreparation> prepared = Array.Empty<TaskPreparation>();
                Exception? failure = null;
                try
                {
                    using var observer = new AgentQueueObservation(waiting => ReportCapacityWait(next, waiting));
                    var results = await executeAsync(
                        next.Root,
                        next.ProjectStateId,
                        next.Project,
                        next.Sources,
                        next.Queue,
                        next.Granularity,
                        stage => ReportStage(next, stage),
                        next.Bulk,
                        next.Cancellation.Token).ConfigureAwait(false);

                    prepared = results;
                    var primary = results.FirstOrDefault(item => item.Status is PreparationStatus.Failed or PreparationStatus.Interrupted)
                        ?? results.FirstOrDefault(item => item.Status == PreparationStatus.NeedsInput)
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
                        primary?.Diagnostic ?? (primary?.Questions is [var first, ..] ? first.Question : null),
                        time.GetUtcNow(), next.Project, next.Sources, next.ProjectStateId,
                        results.SelectMany(result => result.Sources.Select(source => PreparationSourceOutcome.From(result, source)))
                            .ToArray());
                    if (logger is not null)
                    {
                        LogPrepareCompleted(logger, next.RequestId, next.ProjectName, outcome.Status, totalTasks,
                            outcome.Diagnostic ?? "none");
                    }
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    failure = exception;
                    var status = exception is OperationCanceledException ? PreparationStatus.Interrupted : PreparationStatus.Failed;
                    outcome = new(next.RequestId, next.ProjectName, status, 0, exception.Message, time.GetUtcNow(),
                        next.Project, next.Sources, next.ProjectStateId);
                    if (logger is not null)
                    {
                        LogPrepareBackgroundEnded(logger, exception, next.RequestId, next.ProjectName, status, exception.Message);
                    }

                    await publishQueueExitAsync(next.Root, next.ProjectStateId, next.Project, next.ProjectName,
                        next.Sources.Count, status == PreparationStatus.Failed ? exception.Message : null).ConfigureAwait(false);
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

                    if (failure is null)
                    {
                        next.Bulk?.Completion.TrySetResult(prepared);
                    }
                    else
                    {
                        next.Bulk?.Completion.TrySetException(failure);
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
                _ = ProcessQueueAsync();
            }
        }
    }

    private void ReportCapacityWait(QueuedPreparationEntry entry, bool waiting)
    {
        PreparationQueueSnapshot snapshot;
        lock (_queueGate)
        {
            entry.WaitingForAgent = waiting;
            snapshot = BuildQueueSnapshotLocked();
        }

        PreparationQueueChanged?.Invoke(this, new(snapshot));
    }

    private void ReportStage(QueuedPreparationEntry entry, PreparationStage stage)
    {
        PreparationQueueSnapshot snapshot;
        lock (_queueGate)
        {
            entry.Stage = stage;
            snapshot = BuildQueueSnapshotLocked();
        }

        PreparationQueueChanged?.Invoke(this, new(snapshot));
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
            item.IsRunning && !item.WaitingForAgent,
            item.EnqueuedAt,
            item.StartedAt,
            item.WaitingForAgent ? PreparationStage.Waiting : item.Stage,
            item.ProjectStateId)).ToArray();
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

        public BulkIssueGroup? Bulk { get; init; }

        public bool IsRunning { get; set; }

        public bool WaitingForAgent { get; set; }

        public PreparationStage Stage { get; set; }

        public DateTimeOffset? StartedAt { get; set; }

        public CancellationTokenSource Cancellation { get; } = new();
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Enqueued Prepare request {RequestId} for {ProjectName} ({Count} issue(s), queue={Queue}, granularity={Granularity}).")]
    private static partial void LogPrepareEnqueued(ILogger logger, Guid requestId, string projectName, int count,
        bool queue, TaskPreparationGranularity granularity);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Completed Prepare request {RequestId} for {ProjectName}: status={Status}, tasks={TaskCount}, diagnostic={Diagnostic}.")]
    private static partial void LogPrepareCompleted(ILogger logger, Guid requestId, string projectName,
        PreparationStatus status, int taskCount, string diagnostic);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Background Prepare request {RequestId} for {ProjectName} ended with {Status}: {Message}")]
    private static partial void LogPrepareBackgroundEnded(ILogger logger, Exception exception, Guid requestId,
        string projectName, PreparationStatus status, string message);
}