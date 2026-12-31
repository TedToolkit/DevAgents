// -----------------------------------------------------------------------
// <copyright file="ReviewWorkflowService.Execution.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

using DevAgents.Agents;
using DevAgents.Agents.Review;
using DevAgents.Application.Agents;
using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Diagnostics;
using DevAgents.Application.Projects;
using DevAgents.Application.Runtimes;
using DevAgents.Application.Tasks;

namespace DevAgents.Application.Reviews;

public sealed partial class ReviewWorkflowService : IDisposable
{
    private readonly ConcurrentDictionary<(Guid ProjectStateId, int PrNumber), ActiveReviewRun> _activeRuns = [];

    private readonly ConcurrentDictionary<(Guid ProjectStateId, int PrNumber), ReviewExecutionSummary> _summaries = [];

    public event EventHandler<ReviewWorkflowChangedEventArgs>? WorkflowChanged;

    public IReadOnlyList<ReviewExecutionSummary> GetExecutionSummaries(Guid? projectStateId = null)
    {
        return projectStateId is { } id
            ? _summaries.Values.Where(summary => summary.ProjectStateId == id).ToArray()
            : _summaries.Values.ToArray();
    }

    public async Task<IReadOnlyList<ReviewExecutionSummary>> LoadProjectSummariesAsync(
        RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);

        var location = TaskPreparationService.ProjectLocation(_workspace.State, project);
        var persisted = await _repository.ListProjectStatesAsync(
            location.ProjectStateId, project, location.Checkout, cancellationToken).ConfigureAwait(false);

        var observed = _workspace.State.Projects.FirstOrDefault(item => item.Registration.ProjectStateId == location.ProjectStateId)
            ?.Reviews?.Reviews;
        foreach (var saved in persisted)
        {
            var state = saved;
            var key = (location.ProjectStateId, state.NativePullRequestNumber);
            if (_activeRuns.ContainsKey(key) || _commands.ContainsKey(key))
            {
                continue;
            }

            if (state.LatestRound is { Stage: ReviewRoundStage.Queued, }
                && observed?.FirstOrDefault(item => item.PullRequest.Number == state.NativePullRequestNumber
                    && item.PullRequest.Id == state.NativePullRequestId && item.PullRequest.IsOpen)?.PullRequest is { } pr)
            {
                if (_commands.TryAdd(key, 0))
                {
                    using var command = new Command(this, key);
                    var current = await _repository.ReadAsync(location.ProjectStateId, project, location.Checkout,
                        pr.Number, cancellationToken).ConfigureAwait(false);
                    if (!_activeRuns.ContainsKey(key) && current?.NativePullRequestId == pr.Id
                        && current.LatestRound is { Stage: ReviewRoundStage.Queued, } queued
                        && queued.RoundNumber == state.LatestRound.RoundNumber
                        && TaskPreparationService.ProjectLocation(_workspace.State, project) == location)
                    {
                        Launch(location, project, pr, queued);
                    }
                }

                continue;
            }

            if (state.LatestRound is { Stage: ReviewRoundStage.Publishing or ReviewRoundStage.RunningAiReview, } interrupted
                && _commands.TryAdd(key, 0))
            {
                using var command = new Command(this, key);
                var current = await _repository.ReadAsync(location.ProjectStateId, project, location.Checkout,
                    state.NativePullRequestNumber, cancellationToken).ConfigureAwait(false);
                if (_activeRuns.ContainsKey(key) || current?.LatestRound is not { } latestRound
                    || latestRound.RoundNumber != interrupted.RoundNumber || latestRound.Stage != interrupted.Stage)
                {
                    continue;
                }

                if (latestRound.Stage == ReviewRoundStage.Publishing)
                {
                    await PublicationFailedAsync(location.ProjectStateId, location.Checkout, project, current, latestRound,
                        "DevAgents restarted during publication.").ConfigureAwait(false);
                    continue;
                }

                state = ReplaceRound(current, latestRound with
                {
                    Stage = Advance(latestRound.Stage, LifecycleTrigger.Pause),
                    Diagnostic = "AI Review interrupted by restart. Resume to run the Reviewer again.",
                    UpdatedAt = _time.GetUtcNow(),
                });
                await _repository.SaveAsync(location.ProjectStateId, project, location.Checkout, state, cancellationToken)
                    .ConfigureAwait(false);
            }

            var latest = state.LatestRound;
            _summaries.TryAdd(key, new ReviewExecutionSummary(
                location.ProjectStateId,
                project,
                state.NativePullRequestNumber,
                state.ExecutionStatus,
                latest?.RoundNumber,
                latest?.Diagnostic,
                latest?.UpdatedAt ?? _time.GetUtcNow(),
                !string.IsNullOrWhiteSpace(latest?.WorktreePath)));
        }

        return GetExecutionSummaries(location.ProjectStateId);
    }

    public async Task<ReviewWorkspaceState> StartReviewAsync(
        RepositoryIdentity project,
        NativePullRequest pullRequest,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(pullRequest);

        var location = TaskPreparationService.ProjectLocation(_workspace.State, project);
        var key = (location.ProjectStateId, pullRequest.Number);
        using var command = Claim(location.ProjectStateId, pullRequest.Number, allowActive: true);
        if (_activeRuns.ContainsKey(key))
        {
            return await ReadStateAsync(project, pullRequest, cancellationToken).ConfigureAwait(false);
        }

        var state = await ReadStateAsync(project, pullRequest, cancellationToken).ConfigureAwait(false);
        var now = _time.GetUtcNow();
        var latest = state.LatestRound;
        var queuedStage = QueueStage(latest?.Stage);
        var canResumeLatest = latest is { Stage: ReviewRoundStage.Paused or ReviewRoundStage.Failed or ReviewRoundStage.Queued, }
            && (string.IsNullOrWhiteSpace(pullRequest.HeadSha)
                || string.Equals(latest.HeadSha, pullRequest.HeadSha, StringComparison.OrdinalIgnoreCase));

        ReviewRound targetRound;
        if (canResumeLatest && latest is not null)
        {
            targetRound = latest with
            {
                Stage = queuedStage,
                UpdatedAt = now,
                Diagnostic = null,
            };
            state = ReplaceRound(state, targetRound);
        }
        else
        {
            var roundNumber = state.Rounds.Count + 1;
            targetRound = new(
                roundNumber,
                latest?.BaseSha ?? "",
                pullRequest.HeadSha ?? "",
                queuedStage,
                now,
                now,
                "",
                "",
                ReviewVerdict.Comment,
                [],
                [],
                [],
                []);
            state = state with
            {
                LatestObservedHeadSha = string.IsNullOrWhiteSpace(pullRequest.HeadSha)
                    ? state.LatestObservedHeadSha
                    : pullRequest.HeadSha,
                Rounds = [.. state.Rounds, targetRound,],
            };
        }

        await _repository.SaveAsync(location.ProjectStateId, project, location.Checkout, state, cancellationToken)
            .ConfigureAwait(false);

        Launch(location, project, pullRequest, targetRound);
        return state;
    }

    private void Launch((Guid WorkspaceId, Guid ProjectStateId, string Checkout) location, RepositoryIdentity project,
        NativePullRequest pullRequest, ReviewRound targetRound)
    {
        var key = (location.ProjectStateId, pullRequest.Number);
        PublishSummary(
            location.ProjectStateId,
            project,
            pullRequest.Number,
            ReviewExecutionStatus.Queued,
            targetRound.RoundNumber,
            "Waiting for review slot...",
            !string.IsNullOrWhiteSpace(targetRound.WorktreePath));

        var cts = new CancellationTokenSource();
        try
        {
            var active = new ActiveReviewRun(cts);
            if (!_activeRuns.TryAdd(key, active))
            {
                return;
            }

            cts = null;
            active.RunnerTask = Task.Run(
                () => ExecuteBackgroundReviewAsync(
                    location.WorkspaceId,
                    location.ProjectStateId,
                    location.Checkout,
                    project,
                    pullRequest,
                    targetRound.RoundNumber,
                    active),
                CancellationToken.None);
        }
        finally
        {
            cts?.Dispose();
        }
    }

    public async Task<ReviewWorkspaceState> PauseReviewAsync(
        RepositoryIdentity project,
        NativePullRequest pullRequest,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(pullRequest);

        var location = TaskPreparationService.ProjectLocation(_workspace.State, project);
        var key = (location.ProjectStateId, pullRequest.Number);
        using var command = Claim(location.ProjectStateId, pullRequest.Number, allowActive: true);

        if (_activeRuns.TryGetValue(key, out var active))
        {
            await StopActiveRunAsync(active, ReviewControlAction.Pause, cancellationToken).ConfigureAwait(false);
        }

        var state = await ReadStateAsync(project, pullRequest, cancellationToken).ConfigureAwait(false);
        if (state.LatestRound is { Stage: ReviewRoundStage.Queued or ReviewRoundStage.RunningAiReview or ReviewRoundStage.Synced, } round)
        {
            var pausedRound = round with
            {
                Stage = Advance(round.Stage, LifecycleTrigger.Pause),
                UpdatedAt = _time.GetUtcNow(),
            };
            state = ReplaceRound(state, pausedRound);
            await _repository.SaveAsync(location.ProjectStateId, project, location.Checkout, state, cancellationToken)
                .ConfigureAwait(false);
            PublishSummary(
                location.ProjectStateId,
                project,
                pullRequest.Number,
                ReviewExecutionStatus.Paused,
                pausedRound.RoundNumber,
                "Review paused.",
                !string.IsNullOrWhiteSpace(pausedRound.WorktreePath));
        }

        return state;
    }

    public async Task<ReviewWorkspaceState> CancelReviewAsync(
        RepositoryIdentity project,
        NativePullRequest pullRequest,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(pullRequest);

        var location = TaskPreparationService.ProjectLocation(_workspace.State, project);
        var key = (location.ProjectStateId, pullRequest.Number);
        using var command = Claim(location.ProjectStateId, pullRequest.Number, allowActive: true);

        if (_activeRuns.TryGetValue(key, out var active))
        {
            await StopActiveRunAsync(active, ReviewControlAction.Cancel, cancellationToken).ConfigureAwait(false);
        }

        if (_worktrees is not null)
        {
            await _worktrees.RemoveWorktreeAsync(location.Checkout, pullRequest.Number, cancellationToken)
                .ConfigureAwait(false);
        }

        var state = await ReadStateAsync(project, pullRequest, cancellationToken).ConfigureAwait(false);
        if (state.LatestRound is { } round && ReviewTransitions.Allows(state.ExecutionStatus, LifecycleTrigger.Cancel))
        {
            var cancelledRound = round with
            {
                Stage = Advance(round.Stage, LifecycleTrigger.Cancel),
                UpdatedAt = _time.GetUtcNow(),
                WorktreePath = null,
            };
            state = ReplaceRound(state, cancelledRound);
            await _repository.SaveAsync(location.ProjectStateId, project, location.Checkout, state, cancellationToken)
                .ConfigureAwait(false);
            PublishSummary(
                location.ProjectStateId,
                project,
                pullRequest.Number,
                ReviewExecutionStatus.Cancelled,
                cancelledRound.RoundNumber,
                "Review cancelled.",
                hasIsolatedWorktree: false);
        }

        return state;
    }

    public void Dispose()
    {
        if (_runtime is not null)
        {
            _runtime.Changed -= OnRuntimeChanged;
        }

        _reviewGate.Close();
        foreach (var active in _activeRuns.Values)
        {
            active.Cts.Cancel();
            active.Cts.Dispose();
        }

        _activeRuns.Clear();
    }

    private async Task ExecuteBackgroundReviewAsync(
        Guid workspaceId,
        Guid projectStateId,
        string checkout,
        RepositoryIdentity project,
        NativePullRequest pullRequest,
        int roundNumber,
        ActiveReviewRun active)
    {
        var key = (projectStateId, pullRequest.Number);
        var acquired = false;
        var token = active.Cts.Token;

        try
        {
            var state = await ReadStateAsync(project, pullRequest, token).ConfigureAwait(false);
            var round = RequireRound(state, roundNumber);
            var providerToken = await RequireProjectTokenAsync(project, token).ConfigureAwait(false);
            var client = ResolveClient(project.Provider);
            var currentUser = ResolveCurrentAccount(project);
            var progress = Lifecycle.Create(state.ExecutionStatus, ReviewTransitions.Edges);
            var snapshot = await ReadRetry.ExecuteAsync(async () =>
            {
                acquired = await _reviewGate.AcquireAsync(token).ConfigureAwait(false);
                if (!acquired || token.IsCancellationRequested)
                {
                    throw new OperationCanceledException(token);
                }

                await progress.FireAsync(LifecycleTrigger.Dispatch).ConfigureAwait(false);
                PublishSummary(projectStateId, project, pullRequest.Number, progress.State, roundNumber,
                    "Syncing PR/MR snapshot...", !string.IsNullOrWhiteSpace(round.WorktreePath));
                return await client.FetchSnapshotAsync(project, pullRequest.Number, providerToken, currentUser, token)
                    .ConfigureAwait(false);
            }, token, () =>
            {
                _reviewGate.Release();
                acquired = false;
                progress.Fire(LifecycleTrigger.Defer);
                PublishSummary(projectStateId, project, pullRequest.Number, progress.State, roundNumber,
                    "Waiting to retry snapshot sync.", !string.IsNullOrWhiteSpace(round.WorktreePath));
            }).ConfigureAwait(false);
            if (!snapshot.IsAvailable)
            {
                throw new InvalidOperationException(snapshot.UnavailableReason ?? "Unable to fetch PR/MR snapshot from provider.");
            }

            _snapshotCache[(projectStateId, pullRequest.Number, snapshot.HeadSha)] = snapshot;
            var managed = await _managedIssues.ObserveReviewAsync(
                project, pullRequest.Id, pullRequest.Number, pullRequest.Url, snapshot.HeadSha, token)
                .ConfigureAwait(false);

            round = round with
            {
                BaseSha = snapshot.BaseSha,
                HeadSha = snapshot.HeadSha,
                StartSha = snapshot.StartSha,
                Stage = Advance(round.Stage, LifecycleTrigger.Dispatch),
                UpdatedAt = _time.GetUtcNow(),
                ThreadsSnapshot = snapshot.Threads,
                FilesSummary = snapshot.Files.Select(f => f.ToEntry()).ToArray(),
                Diagnostic = null,
            };
            state = state with
            {
                ManagedReviewId = managed.Id,
                LatestObservedHeadSha = snapshot.HeadSha,
            };
            state = ReplaceRound(state, round);
            await _repository.SaveAsync(projectStateId, project, checkout, state, token).ConfigureAwait(false);

            (state, round, var worktree) = await PrepareReviewWorktreeAsync(
                projectStateId, checkout, project, pullRequest, state, round, snapshot, providerToken, token)
                .ConfigureAwait(false);

            PublishSummary(
                projectStateId,
                project,
                pullRequest.Number,
                ReviewExecutionStatus.Running,
                roundNumber,
                string.Create(CultureInfo.InvariantCulture, $"Running AI Reviewer for r{roundNumber}..."),
                worktree?.IsIsolatedWorktree == true);

            state = await ExecuteAiReviewStageAsync(
                workspaceId, projectStateId, checkout, project, pullRequest, state, round, snapshot, worktree, token)
                .ConfigureAwait(false);

            var finalRound = state.Rounds.FirstOrDefault(r => r.RoundNumber == roundNumber);
            var finalStatus = state.ExecutionStatus;
            PublishSummary(
                projectStateId,
                project,
                pullRequest.Number,
                finalStatus,
                roundNumber,
                finalStatus == ReviewExecutionStatus.ReadyForTriage
                    ? string.Create(
                        CultureInfo.InvariantCulture,
                        $"r{roundNumber} ready for triage ({finalRound?.Findings.Count ?? 0} finding(s)).")
                    : finalRound?.Diagnostic,
                !string.IsNullOrWhiteSpace(finalRound?.WorktreePath));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested && active.StopReason is null)
        {
            // Shutdown preserves a queued request. Startup pauses an interrupted AI run without replaying it.
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            var isCancel = active.StopReason == ReviewControlAction.Cancel;
            var trigger = isCancel ? LifecycleTrigger.Cancel : LifecycleTrigger.Pause;
            var targetStatus = isCancel ? ReviewExecutionStatus.Cancelled : ReviewExecutionStatus.Paused;

            if (isCancel && _worktrees is not null)
            {
                await _worktrees.RemoveWorktreeAsync(checkout, pullRequest.Number, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            var state = await ReadStateAsync(project, pullRequest, CancellationToken.None).ConfigureAwait(false);
            if (state.Rounds.FirstOrDefault(r => r.RoundNumber == roundNumber) is { } current
                && ReviewTransitions.Allows(ReviewTransitions.Status(current.Stage), trigger))
            {
                var stopped = current with
                {
                    Stage = Advance(current.Stage, trigger),
                    UpdatedAt = _time.GetUtcNow(),
                    WorktreePath = isCancel ? null : current.WorktreePath,
                };
                state = ReplaceRound(state, stopped);
                await _repository.SaveAsync(projectStateId, project, checkout, state, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            else
            {
                return;
            }

            PublishSummary(
                projectStateId,
                project,
                pullRequest.Number,
                targetStatus,
                roundNumber,
                isCancel ? "Review cancelled." : "Review paused.",
                hasIsolatedWorktree: !isCancel);
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or JsonException
            or IOException or HttpRequestException or NotSupportedException or UnauthorizedAccessException
            or TimeoutException or OperationCanceledException)
        {
            if (_logger is not null)
            {
                LogAiReviewFailed(_logger, ex, pullRequest.Number, roundNumber);
            }

            var state = await ReadStateAsync(project, pullRequest, CancellationToken.None).ConfigureAwait(false);
            if (state.Rounds.FirstOrDefault(r => r.RoundNumber == roundNumber) is { } current
                && ReviewTransitions.Allows(ReviewTransitions.Status(current.Stage), LifecycleTrigger.Fail))
            {
                var failed = current with
                {
                    Stage = Advance(current.Stage, LifecycleTrigger.Fail),
                    UpdatedAt = _time.GetUtcNow(),
                    Diagnostic = ex.Message,
                };
                state = ReplaceRound(state, failed);
                await _repository.SaveAsync(projectStateId, project, checkout, state, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            else
            {
                return;
            }

            PublishSummary(
                projectStateId,
                project,
                pullRequest.Number,
                ReviewExecutionStatus.Failed,
                roundNumber,
                ex.Message,
                hasIsolatedWorktree: false);
        }
        finally
        {
            if (acquired)
            {
                _reviewGate.Release();
            }

            _activeRuns.TryRemove(key, out _);
            active.Cts.Dispose();
        }
    }

    private static async Task StopActiveRunAsync(
        ActiveReviewRun active,
        ReviewControlAction action,
        CancellationToken cancellationToken)
    {
        active.StopReason = action;
        await active.Cts.CancelAsync().ConfigureAwait(false);
        if (active.RunnerTask is not { } runner)
        {
            return;
        }

        try
        {
            await runner.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Caller cancelled wait or runner finished via cancellation.
        }
        catch (TimeoutException)
        {
            // Runner is still winding down.
        }
    }

    private async Task<(ReviewWorkspaceState State, ReviewRound Round, ReviewWorktreeHandle? Worktree)> PrepareReviewWorktreeAsync(
        Guid projectStateId,
        string checkout,
        RepositoryIdentity project,
        NativePullRequest pullRequest,
        ReviewWorkspaceState state,
        ReviewRound round,
        ReviewSnapshot snapshot,
        string? token,
        CancellationToken cancellationToken)
    {
        if (_worktrees is null)
        {
            return (state, round, null);
        }

        var worktree = await _worktrees.EnsureReadOnlyWorktreeAsync(
            checkout,
            project.Provider,
            pullRequest.Number,
            pullRequest.SourceBranch,
            snapshot.HeadSha,
            snapshot.BaseSha,
            token,
            cancellationToken).ConfigureAwait(false);
        if (worktree is null)
        {
            return (state, round, null);
        }

        var updatedRound = round with
        {
            WorktreePath = worktree.IsIsolatedWorktree ? worktree.WorktreePath : null,
            CheckedOutSha = worktree.HeadSha,
        };
        var updatedState = ReplaceRound(state, updatedRound);
        await _repository.SaveAsync(projectStateId, project, checkout, updatedState, cancellationToken)
            .ConfigureAwait(false);
        return (updatedState, updatedRound, worktree);
    }

    private async Task<ReviewWorkspaceState> ExecuteAiReviewStageAsync(
        Guid workspaceId,
        Guid projectStateId,
        string checkout,
        RepositoryIdentity project,
        NativePullRequest pullRequest,
        ReviewWorkspaceState state,
        ReviewRound runningRound,
        ReviewSnapshot snapshot,
        ReviewWorktreeHandle? worktree,
        CancellationToken cancellationToken)
    {
        var roleAssignment = _workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Reviewer);
        var outputLanguage = _workspace.ResolveEffectiveOutputLanguage(project, null);
        var contextMap = BuildContextMap(project, pullRequest.TargetBranch, runningRound.HeadSha);
        var priorRounds = state.Rounds.Where(r => r.RoundNumber < runningRound.RoundNumber).ToArray();
        var prompt = PullRequestReviewPromptBuilder.Build(
            pullRequest,
            snapshot,
            contextMap,
            outputLanguage,
            priorRounds,
            hasIsolatedWorktree: worktree?.IsIsolatedWorktree == true);
        var schema = StrictJsonSchemaBuilder.Build(AgentReviewJsonContext.Default.TaskReviewPayload);

        var workingDirectory = worktree is { IsIsolatedWorktree: true, }
            ? worktree.WorktreePath
            : checkout;
        var permit = new DispatchPermit(
            workspaceId,
            projectStateId,
            project,
            pullRequest.Number,
            runningRound.RoundNumber,
            pullRequest.TargetBranch,
            workingDirectory,
            AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode,
            readOnlyFrame: true,
            _time.GetUtcNow());

        var result = await _agents.ExecuteStageAsync(
            permit,
            prompt,
            progress: null,
            outputSchema: schema,
            credentialVariable: null,
            roleAssignment: roleAssignment,
            cancellationToken: cancellationToken,
            archiveSessionAfterCompletion: true,
            diagnosticContext: new AgentDiagnosticContext(
                Source: "ReviewWorkflow",
                ProjectStateId: projectStateId,
                ObjectKind: "Review",
                ObjectId: state.ManagedReviewId ?? pullRequest.Number,
                Stage: $"r{runningRound.RoundNumber}-AIReview",
                Role: nameof(AgentRole.Reviewer))).ConfigureAwait(false);

        if (result.Status == AgentRunStatus.Canceled || cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (result.Status != AgentRunStatus.Completed || string.IsNullOrWhiteSpace(result.FinalResponse))
        {
            var reason = result.Diagnostic ?? $"AI Review ended with status {result.Status}.";
            var failedRound = runningRound with
            {
                Stage = Advance(runningRound.Stage, LifecycleTrigger.Fail),
                UpdatedAt = _time.GetUtcNow(),
                Diagnostic = reason,
                AgentRunId = result.RunId,
                AgentSessionId = result.SessionId,
            };
            state = ReplaceRound(state, failedRound);
            await _repository.SaveAsync(projectStateId, project, checkout, state, cancellationToken)
                .ConfigureAwait(false);
            return state;
        }

        var payload = JsonSerializer.Deserialize(result.FinalResponse, AgentReviewJsonContext.Default.TaskReviewPayload)
            ?? throw new InvalidDataException("AI Reviewer returned an empty review payload.");

        var findings = MapFindings(payload.Findings);
        var threadEvaluations = MapThreadEvaluations(snapshot.Threads, payload.ThreadEvaluations);
        var missingItems = NormalizeMissingItems(payload.MissingItems);
        var verdict = MapVerdict(payload.Verdict, findings);
        var summary = payload.Summary?.Trim() ?? "";

        var triageRound = runningRound with
        {
            Stage = Advance(runningRound.Stage, LifecycleTrigger.FinishReview),
            UpdatedAt = _time.GetUtcNow(),
            AiSummary = summary,
            TriageSummary = summary,
            SelectedVerdict = verdict,
            Findings = findings,
            ThreadEvaluations = threadEvaluations,
            Diagnostic = null,
            AgentRunId = result.RunId,
            AgentSessionId = result.SessionId,
            MissingItems = missingItems,
        };
        state = ReplaceRound(state, triageRound);
        await _repository.SaveAsync(projectStateId, project, checkout, state, cancellationToken)
            .ConfigureAwait(false);
        return state;
    }

    private int GetMaxConcurrentReviews()
    {
        return _runtime?.State.Preference.EffectiveMaxConcurrentReviews
            ?? RuntimePreference.DEFAULT_MAX_CONCURRENT_REVIEWS;
    }

    private void OnRuntimeChanged(object? sender, RuntimeStateChangedEventArgs args)
    {
        _reviewGate.NotifyLimitChanged();
    }

    private void PublishSummary(
        in Guid projectStateId,
        RepositoryIdentity project,
        int pullRequestNumber,
        ReviewExecutionStatus status,
        int? roundNumber,
        string? stageMessage,
        bool hasIsolatedWorktree)
    {
        _summaries[(projectStateId, pullRequestNumber)] = new(
            projectStateId,
            project,
            pullRequestNumber,
            status,
            roundNumber,
            stageMessage,
            _time.GetUtcNow(),
            hasIsolatedWorktree);
        WorkflowChanged?.Invoke(
            this,
            new ReviewWorkflowChangedEventArgs(projectStateId, project, pullRequestNumber, status, stageMessage));
    }

    private sealed class ActiveReviewRun(CancellationTokenSource cts)
    {
        public CancellationTokenSource Cts { get; } = cts;

        public ReviewControlAction? StopReason { get; set; }

        public Task? RunnerTask { get; set; }
    }
}