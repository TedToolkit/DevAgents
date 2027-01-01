// -----------------------------------------------------------------------
// <copyright file="ReviewWorkflowService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using DevAgents.Agents;
using DevAgents.Agents.Review;
using DevAgents.Application.Agents;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Projects;
using DevAgents.Application.Runtimes;
using DevAgents.Application.Workspaces;

using Microsoft.Extensions.Logging;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Reviews;

[Singleton]
public sealed partial class ReviewWorkflowService : IReviewWorkflowService
{
    private readonly WorkspaceService _workspace;

    private readonly IReviewRoundRepository _repository;

    private readonly IEnumerable<IReviewProviderClient> _providerClients;

    private readonly IAgentExecutionGateway _agents;

    private readonly IManagedIssueService _managedIssues;

    private readonly TimeProvider _time;

    private readonly ILogger<ReviewWorkflowService>? _logger;

    private readonly RuntimeService? _runtime;

    private readonly IReviewWorktreeManager? _worktrees;

    private readonly DynamicConcurrencyGate _reviewGate;

    private readonly ConcurrentDictionary<(Guid ProjectStateId, int PrNumber, string HeadSha), ReviewSnapshot> _snapshotCache = [];

    public ReviewWorkflowService(
        WorkspaceService workspace,
        IReviewRoundRepository repository,
        IEnumerable<IReviewProviderClient> providerClients,
        IAgentExecutionGateway agents,
        IManagedIssueService managedIssues,
        TimeProvider time,
        ILogger<ReviewWorkflowService>? logger = null,
        RuntimeService? runtime = null,
        IReviewWorktreeManager? worktrees = null)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(providerClients);
        ArgumentNullException.ThrowIfNull(agents);
        ArgumentNullException.ThrowIfNull(managedIssues);
        ArgumentNullException.ThrowIfNull(time);

        _workspace = workspace;
        _repository = repository;
        _providerClients = providerClients;
        _agents = agents;
        _managedIssues = managedIssues;
        _time = time;
        _logger = logger;
        _runtime = runtime;
        _worktrees = worktrees;
        _reviewGate = new(GetMaxConcurrentReviews);
        if (_runtime is null)
        {
            return;
        }

        _runtime.Changed += OnRuntimeChanged;
    }

    [Singleton<IReviewWorkflowService>]
    internal static IReviewWorkflowService AsContract(ReviewWorkflowService service)
    {
        return service;
    }

    internal Task<ReviewWorkspaceState> InWorkspaceAsync(BulkActionTarget target,
        Func<Task<ReviewWorkspaceState>> operation, in CancellationToken cancellationToken = default)
    {
        return _workspace.WithReviewOwnerAsync(target, operation, cancellationToken);
    }

    public async Task<ReviewWorkspaceState> ReadStateAsync(
        RepositoryIdentity project,
        NativePullRequest pullRequest,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(pullRequest);

        var location = _workspace.ReviewLocation(project);
        var existing = await _repository.ReadAsync(
            location.ProjectStateId, project, location.Checkout, pullRequest.Number, cancellationToken).ConfigureAwait(false);
        var managedReviews = await _managedIssues.ReadReviewsAsync(project, cancellationToken).ConfigureAwait(false);
        var managed = managedReviews.FirstOrDefault(r =>
            r.NativeId == pullRequest.Id || r.NativeNumber == pullRequest.Number);

        var state = existing ?? new(
            project,
            pullRequest.Id,
            pullRequest.Number,
            pullRequest.Url,
            managed?.Id,
            pullRequest.HeadSha,
            []);

        if (managed is not null && state.ManagedReviewId != managed.Id)
        {
            state = state with { ManagedReviewId = managed.Id, };
        }

        if (!string.IsNullOrWhiteSpace(pullRequest.HeadSha)
            && !string.Equals(state.LatestObservedHeadSha, pullRequest.HeadSha, StringComparison.OrdinalIgnoreCase))
        {
            state = state with { LatestObservedHeadSha = pullRequest.HeadSha, };
        }

        return state;
    }

    public async Task<ReviewSnapshot> LoadDiffSnapshotAsync(
        RepositoryIdentity project,
        NativePullRequest pullRequest,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(pullRequest);

        var location = _workspace.ReviewLocation(project);
        var headKey = pullRequest.HeadSha ?? "";
        if (!string.IsNullOrEmpty(headKey)
            && _snapshotCache.TryGetValue((location.ProjectStateId, pullRequest.Number, headKey), out var cached))
        {
            return cached;
        }

        var token = await _workspace.TryReadProjectTokenAsync(project, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
        {
            return new ReviewSnapshot(
                pullRequest.Number,
                "",
                pullRequest.HeadSha ?? "",
                _time.GetUtcNow(),
                [],
                [],
                "Unavailable",
                IsAvailable: false,
                UnavailableReason: "A connected provider account token is required to load PR/MR diffs.");
        }

        var client = ResolveClient(project.Provider);
        var currentUser = ResolveCurrentAccount(project);
        var snapshot = await ReadRetry.ExecuteAsync(
            () => client.FetchSnapshotAsync(project, pullRequest.Number, token, currentUser, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        if (snapshot.IsAvailable && !string.IsNullOrWhiteSpace(snapshot.HeadSha))
        {
            _snapshotCache[(location.ProjectStateId, pullRequest.Number, snapshot.HeadSha)] = snapshot;
        }

        return snapshot;
    }

    public async Task<(ReviewWorkspaceState State, ReviewSnapshot Snapshot, ReviewRound Round)> SyncSnapshotRoundAsync(
        RepositoryIdentity project,
        NativePullRequest pullRequest,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(pullRequest);

        var location = _workspace.ReviewLocation(project);
        using var command = Claim(location.ProjectStateId, pullRequest.Number);
        var token = await RequireProjectTokenAsync(project, cancellationToken).ConfigureAwait(false);
        var client = ResolveClient(project.Provider);
        var currentUser = ResolveCurrentAccount(project);

        var snapshot = await ReadRetry.ExecuteAsync(
            () => client.FetchSnapshotAsync(project, pullRequest.Number, token, currentUser, cancellationToken),
            cancellationToken).ConfigureAwait(false);
        if (!snapshot.IsAvailable)
        {
            throw new InvalidOperationException(snapshot.UnavailableReason ?? "Unable to fetch PR/MR snapshot from provider.");
        }

        _snapshotCache[(location.ProjectStateId, pullRequest.Number, snapshot.HeadSha)] = snapshot;

        var managed = await _managedIssues.ObserveReviewAsync(
            project, pullRequest.Id, pullRequest.Number, pullRequest.Url, snapshot.HeadSha, cancellationToken)
            .ConfigureAwait(false);

        var state = await ReadStateAsync(project, pullRequest, cancellationToken).ConfigureAwait(false);
        var now = _time.GetUtcNow();
        var roundNumber = state.Rounds.Count + 1;
        var round = new ReviewRound(
            roundNumber,
            snapshot.BaseSha,
            snapshot.HeadSha,
            ReviewRoundStage.Synced,
            now,
            now,
            "",
            "",
            ReviewVerdict.Comment,
            [],
            [],
            snapshot.Threads,
            snapshot.Files.Select(f => f.ToEntry()).ToArray(),
            StartSha: snapshot.StartSha);

        var updated = state with
        {
            ManagedReviewId = managed.Id,
            LatestObservedHeadSha = snapshot.HeadSha,
            Rounds = [.. state.Rounds, round,],
        };
        await _repository.SaveAsync(location.ProjectStateId, project, location.Checkout, updated, cancellationToken)
            .ConfigureAwait(false);

        PublishSummary(location.ProjectStateId, project, pullRequest.Number, updated.ExecutionStatus, roundNumber,
            round.Diagnostic, hasIsolatedWorktree: false);
        return (updated, snapshot, round);
    }

    public async Task<ReviewWorkspaceState> RunAiReviewAsync(
        RepositoryIdentity project,
        NativePullRequest pullRequest,
        int roundNumber,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(pullRequest);

        var location = _workspace.ReviewLocation(project);
        using var command = Claim(location.ProjectStateId, pullRequest.Number);
        var state = await ReadStateAsync(project, pullRequest, cancellationToken).ConfigureAwait(false);
        var round = RequireRound(state, roundNumber);
        if (state.LatestRound != round || !ReviewTransitions.CanTriage(round.Stage))
        {
            throw new InvalidOperationException($"Review round r{roundNumber} is read-only in its current state.");
        }

        var snapshot = await EnsureSnapshotForRoundAsync(
            location.ProjectStateId, project, pullRequest, round, cancellationToken).ConfigureAwait(false);

        var runningRound = round with
        {
            Stage = round.Stage == ReviewRoundStage.Synced
                ? ReviewRoundStage.RunningAiReview
                : Advance(QueueStage(round.Stage), LifecycleTrigger.Dispatch),
            UpdatedAt = _time.GetUtcNow(),
            Diagnostic = null,
        };
        state = ReplaceRound(state, runningRound);
        await _repository.SaveAsync(location.ProjectStateId, project, location.Checkout, state, cancellationToken)
            .ConfigureAwait(false);

        PublishSummary(
            location.ProjectStateId,
            project,
            pullRequest.Number,
            ReviewExecutionStatus.Running,
            roundNumber,
            string.Create(CultureInfo.InvariantCulture, $"Running AI Reviewer for r{roundNumber}..."),
            !string.IsNullOrWhiteSpace(runningRound.WorktreePath));

        try
        {
            var providerToken = await _workspace.TryReadProjectTokenAsync(project, cancellationToken).ConfigureAwait(false);
            (state, runningRound, var worktree) = await PrepareReviewWorktreeAsync(
                location.ProjectStateId,
                location.Checkout,
                project,
                pullRequest,
                state,
                runningRound,
                snapshot,
                providerToken,
                cancellationToken).ConfigureAwait(false);

            state = await ExecuteAiReviewStageAsync(
                location.WorkspaceId,
                location.ProjectStateId,
                location.Checkout,
                project,
                pullRequest,
                state,
                runningRound,
                snapshot,
                worktree,
                cancellationToken).ConfigureAwait(false);

            var finalRound = state.Rounds.FirstOrDefault(r => r.RoundNumber == roundNumber);
            PublishSummary(
                location.ProjectStateId,
                project,
                pullRequest.Number,
                state.ExecutionStatus,
                roundNumber,
                finalRound?.Diagnostic,
                !string.IsNullOrWhiteSpace(finalRound?.WorktreePath));
            return state;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            var paused = runningRound with
            {
                Stage = Advance(runningRound.Stage, LifecycleTrigger.Pause),
                UpdatedAt = _time.GetUtcNow(),
            };
            state = ReplaceRound(state, paused);
            await _repository.SaveAsync(location.ProjectStateId, project, location.Checkout, state, CancellationToken.None)
                .ConfigureAwait(false);
            PublishSummary(location.ProjectStateId, project, pullRequest.Number, state.ExecutionStatus, roundNumber,
                "Review paused.", !string.IsNullOrWhiteSpace(paused.WorktreePath));
            throw;
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or JsonException
            or IOException or HttpRequestException or NotSupportedException or TimeoutException or OperationCanceledException)
        {
            if (_logger is not null)
            {
                LogAiReviewFailed(_logger, ex, pullRequest.Number, roundNumber);
            }

            var failedRound = runningRound with
            {
                Stage = Advance(runningRound.Stage, LifecycleTrigger.Fail),
                UpdatedAt = _time.GetUtcNow(),
                Diagnostic = ex.Message,
            };
            state = ReplaceRound(state, failedRound);
            await _repository.SaveAsync(location.ProjectStateId, project, location.Checkout, state, cancellationToken)
                .ConfigureAwait(false);
            PublishSummary(
                location.ProjectStateId,
                project,
                pullRequest.Number,
                ReviewExecutionStatus.Failed,
                roundNumber,
                ex.Message,
                hasIsolatedWorktree: false);
            return state;
        }
    }

    public async Task<ReviewWorkspaceState> SaveTriageAsync(
        RepositoryIdentity project,
        NativePullRequest pullRequest,
        ReviewTriageUpdate update,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(pullRequest);
        ArgumentNullException.ThrowIfNull(update);

        var location = _workspace.ReviewLocation(project);
        using var command = Claim(location.ProjectStateId, pullRequest.Number);
        var state = await ReadStateAsync(project, pullRequest, cancellationToken).ConfigureAwait(false);
        var round = RequireRound(state, update.RoundNumber);
        if (state.LatestRound != round || !ReviewTransitions.CanTriage(round.Stage))
        {
            throw new InvalidOperationException($"Review round r{update.RoundNumber} is read-only in its current state.");
        }

        var updatedRound = ApplyTriageToRound(round, update.Summary, update.Verdict, update.Findings, update.ThreadSelections);
        updatedRound = updatedRound with { UpdatedAt = _time.GetUtcNow(), };
        state = ReplaceRound(state, updatedRound);
        await _repository.SaveAsync(location.ProjectStateId, project, location.Checkout, state, cancellationToken)
            .ConfigureAwait(false);
        return state;
    }

    public async Task<ReviewPublishResult> PublishAndResolveAsync(
        RepositoryIdentity project,
        NativePullRequest pullRequest,
        ReviewPublishRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(pullRequest);
        ArgumentNullException.ThrowIfNull(request);

        var location = _workspace.ReviewLocation(project);
        using var command = Claim(location.ProjectStateId, pullRequest.Number);
        var state = await ReadStateAsync(project, pullRequest, cancellationToken).ConfigureAwait(false);
        var round = RequireRound(state, request.RoundNumber);
        if (state.LatestRound != round || !ReviewTransitions.CanTriage(round.Stage))
        {
            throw new InvalidOperationException($"Review round r{request.RoundNumber} is not available for publication.");
        }

        var token = await RequireProjectTokenAsync(project, cancellationToken).ConfigureAwait(false);
        var client = ResolveClient(project.Provider);

        // Stale-head check before any remote write.
        var currentHead = await ReadRetry.ExecuteAsync(
            () => client.GetCurrentHeadShaAsync(project, pullRequest.Number, token, cancellationToken),
            cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(currentHead)
            && !string.Equals(currentHead, request.ExpectedHeadSha, StringComparison.OrdinalIgnoreCase)
            && !request.AllowForceWhenHeadChanged)
        {
            var staleState = state with { LatestObservedHeadSha = currentHead, };
            await _repository.SaveAsync(location.ProjectStateId, project, location.Checkout, staleState, cancellationToken)
                .ConfigureAwait(false);
            return new ReviewPublishResult(
                Succeeded: false,
                IsStaleHead: true,
                CurrentRemoteHeadSha: currentHead,
                Round: round,
                Message: $"Remote head changed from {ShortSha(request.ExpectedHeadSha)} to {ShortSha(currentHead)}. Re-review before publishing or confirm force publish.");
        }

        var threadSelectionMap = request.ThreadIdsToResolve
            .Distinct(StringComparer.Ordinal)
            .ToDictionary(id => id, _ => true, StringComparer.Ordinal);
        round = ApplyTriageToRound(round, request.Summary, request.Verdict, request.SelectedFindings, threadSelectionMap);

        var snapshot = await EnsureSnapshotForRoundAsync(
            location.ProjectStateId, project, pullRequest, round, cancellationToken).ConfigureAwait(false);
        var hunkMap = UnifiedDiffHunkMap.Parse(snapshot.Files);
        var filesByPath = snapshot.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);

        var inlineComments = new List<ReviewProviderInlineComment>();
        var generalFallbackFindings = new List<ReviewFinding>();

        foreach (var finding in round.Findings)
        {
            if (finding.IsDismissed || !finding.IsSelected)
            {
                continue;
            }

            filesByPath.TryGetValue(finding.FilePath, out var diffFile);
            if (hunkMap.TryResolveAnchor(diffFile, finding.Side, finding.StartLine, finding.EndLine,
                out var resolvedLine, out var resolvedStartLine))
            {
                inlineComments.Add(new ReviewProviderInlineComment(
                    finding.Id,
                    finding.FilePath,
                    finding.Side,
                    resolvedLine,
                    resolvedStartLine,
                    FormatFindingBody(finding)));
            }
            else
            {
                generalFallbackFindings.Add(finding);
            }
        }

        var fullSummaryBody = BuildPublicationSummaryBody(round.TriageSummary, generalFallbackFindings, round.MissingItems);
        var payload = new ReviewProviderPublishPayload(
            round.HeadSha,
            round.BaseSha,
            round.StartSha,
            fullSummaryBody,
            round.SelectedVerdict,
            inlineComments);

        round = round with
        {
            Stage = Advance(round.Stage, LifecycleTrigger.Publish),
            UpdatedAt = _time.GetUtcNow(),
        };
        state = ReplaceRound(state, round);
        await _repository.SaveAsync(location.ProjectStateId, project, location.Checkout, state, cancellationToken)
            .ConfigureAwait(false);
        PublishSummary(
            location.ProjectStateId,
            project,
            pullRequest.Number,
            ReviewExecutionStatus.Publishing,
            round.RoundNumber,
            "Publishing review to remote...",
            !string.IsNullOrWhiteSpace(round.WorktreePath));

        ReviewProviderPublishResult publishResult;
        try
        {
            publishResult = await client.PublishReviewAsync(project, pullRequest.Number, payload, token, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await PublicationFailedAsync(location.ProjectStateId, location.Checkout, project, state, round, exception.Message)
                .ConfigureAwait(false);
            throw;
        }

        var fallbackIds = new HashSet<string>(
            generalFallbackFindings.Select(f => f.Id).Concat(publishResult.FallbackFindingIds),
            StringComparer.Ordinal);

        var threadIdsToResolve = request.ThreadIdsToResolve
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        IReadOnlyDictionary<string, string?> resolutionOutcomes = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (threadIdsToResolve.Length > 0)
        {
            try
            {
                resolutionOutcomes = await client.ResolveThreadsAsync(project, pullRequest.Number, threadIdsToResolve,
                    token, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is InvalidOperationException or IOException or HttpRequestException
                or TimeoutException or OperationCanceledException or NotSupportedException or JsonException or UnauthorizedAccessException)
            {
                resolutionOutcomes = threadIdsToResolve.ToDictionary(id => id, _ => (string?)exception.Message,
                    StringComparer.Ordinal);
            }
        }

        var resolvedIds = new HashSet<string>(StringComparer.Ordinal);
        var failedResolutions = new List<string>();
        foreach (var threadId in threadIdsToResolve)
        {
            if (resolutionOutcomes.TryGetValue(threadId, out var error) && !string.IsNullOrWhiteSpace(error))
            {
                failedResolutions.Add($"{threadId}: {error}");
            }
            else
            {
                resolvedIds.Add(threadId);
            }
        }

        var updatedFindings = round.Findings.Select(f =>
        {
            var commentId = publishResult.PublishedCommentIdsByFindingId.GetValueOrDefault(f.Id);
            var isFallback = fallbackIds.Contains(f.Id);
            return f with
            {
                PublishedAsGeneralFallback = isFallback,
                PublishedCommentId = commentId ?? f.PublishedCommentId,
            };
        }).ToArray();

        var updatedEvaluations = round.ThreadEvaluations.Select(e => e with
        {
            ResolvedRemotely = e.ResolvedRemotely || resolvedIds.Contains(e.ThreadId),
        }).ToArray();

        var publishedCount = updatedFindings.Count(f => !f.IsDismissed && f.IsSelected);
        var receipt = new ReviewPublicationReceipt(
            _time.GetUtcNow(),
            currentHead ?? round.HeadSha,
            round.SelectedVerdict,
            fullSummaryBody,
            publishResult.NativeReviewId,
            publishedCount,
            fallbackIds.Count,
            resolvedIds.Count,
            failedResolutions);

        var publishedRound = round with
        {
            Stage = Advance(round.Stage, LifecycleTrigger.ConfirmPublication),
            UpdatedAt = _time.GetUtcNow(),
            Findings = updatedFindings,
            ThreadEvaluations = updatedEvaluations,
            Receipt = receipt,
            WorktreePath = null,
            Diagnostic = failedResolutions.Count > 0
                ? $"Published review, but {failedResolutions.Count} thread resolution(s) failed."
                : null,
        };

        state = ReplaceRound(state, publishedRound);
        await _repository.SaveAsync(location.ProjectStateId, project, location.Checkout, state, CancellationToken.None)
            .ConfigureAwait(false);

        PublishSummary(
            location.ProjectStateId,
            project,
            pullRequest.Number,
            ReviewExecutionStatus.Published,
            publishedRound.RoundNumber,
            publishedRound.Diagnostic ?? $"Published r{publishedRound.RoundNumber}.",
            hasIsolatedWorktree: false);

        if (_worktrees is not null)
        {
            try
            {
                await _worktrees.RemoveWorktreeAsync(location.Checkout, pullRequest.Number, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                if (_logger is not null)
                {
                    LogCleanupFailed(_logger, exception, pullRequest.Number);
                }
            }
        }

        return new ReviewPublishResult(
            Succeeded: true,
            IsStaleHead: false,
            CurrentRemoteHeadSha: currentHead ?? round.HeadSha,
            Round: publishedRound,
            Message: $"Published r{round.RoundNumber} ({publishedCount} comment(s), {resolvedIds.Count} thread(s) resolved).");
    }

    private IReviewProviderClient ResolveClient(RepositoryPlatform platform)
    {
        return _providerClients.FirstOrDefault(client => client.Platform == platform)
            ?? throw new NotSupportedException($"Review workflow is not supported for platform {platform}.");
    }

    private NativeAccount? ResolveCurrentAccount(RepositoryIdentity project)
    {
        var registration = _workspace.ReviewState.Projects
            .FirstOrDefault(item => item.Registration.Identity == project)?.Registration;
        if (registration?.ConnectionId is not { } connectionId)
        {
            return null;
        }

        var connection = _workspace.ReviewState.Connections
            .FirstOrDefault(c => c.Connection.Id == connectionId)?.Connection;
        return connection is null ? null : new NativeAccount(connection.AccountId, connection.LastKnownLogin);
    }

    private async Task<string> RequireProjectTokenAsync(RepositoryIdentity project, CancellationToken cancellationToken)
    {
        var token = await _workspace.TryReadProjectTokenAsync(project, cancellationToken).ConfigureAwait(false);
        return !string.IsNullOrWhiteSpace(token)
            ? token
            : throw new InvalidOperationException("Connect a GitHub or GitLab account before running Review operations.");
    }

    private async Task<ReviewSnapshot> EnsureSnapshotForRoundAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        NativePullRequest pullRequest,
        ReviewRound round,
        CancellationToken cancellationToken)
    {
        if (_snapshotCache.TryGetValue((projectStateId, pullRequest.Number, round.HeadSha), out var cached))
        {
            return cached;
        }

        var token = await RequireProjectTokenAsync(project, cancellationToken).ConfigureAwait(false);
        var client = ResolveClient(project.Provider);
        var currentUser = ResolveCurrentAccount(project);
        var snapshot = await ReadRetry.ExecuteAsync(
            () => client.FetchSnapshotAsync(project, pullRequest.Number, token, currentUser, cancellationToken),
            cancellationToken).ConfigureAwait(false);
        if (snapshot.IsAvailable && !string.IsNullOrWhiteSpace(snapshot.HeadSha))
        {
            _snapshotCache[(projectStateId, pullRequest.Number, snapshot.HeadSha)] = snapshot;
        }

        return snapshot;
    }

    private string BuildContextMap(RepositoryIdentity project, string branch, string revision)
    {
        var setup = _workspace.ReviewState.Projects
            .FirstOrDefault(item => item.Registration.Identity == project)?.Setup;
        if (setup is not null)
        {
            return ProjectContextMapBuilder.BuildPromptContext(setup, ProjectContextRole.Reviewer, hasReadTools: true);
        }

        var shortSha = ShortSha(revision);
        return $"## Repository Context Map\n\nBranch: `{branch}` (`{shortSha}`) · Verification script: not configured";
    }

    private static ReviewRound RequireRound(ReviewWorkspaceState state, int roundNumber)
    {
        return state.Rounds.FirstOrDefault(r => r.RoundNumber == roundNumber)
            ?? throw new InvalidOperationException($"Review round r{roundNumber} was not found.");
    }

    private static ReviewWorkspaceState ReplaceRound(ReviewWorkspaceState state, ReviewRound updated)
    {
        var list = state.Rounds.Select(r => r.RoundNumber == updated.RoundNumber ? updated : r).ToArray();
        return state with { Rounds = list, };
    }

    private static ReviewRound ApplyTriageToRound(
        ReviewRound round,
        string summary,
        ReviewVerdict verdict,
        IReadOnlyList<ReviewFindingTriageInput> findingInputs,
        IReadOnlyDictionary<string, bool> threadSelections)
    {
        var findingMap = findingInputs.ToDictionary(f => f.FindingId, StringComparer.Ordinal);
        var updatedFindings = round.Findings.Select(f =>
        {
            if (!findingMap.TryGetValue(f.Id, out var input))
            {
                return f;
            }

            return f with
            {
                EditedBody = string.Equals(input.Body, f.Body, StringComparison.Ordinal) ? null : input.Body,
                IsSelected = input.IsSelected && !input.IsDismissed,
                IsDismissed = input.IsDismissed,
            };
        }).ToArray();

        var updatedEvaluations = round.ThreadEvaluations.Select(e =>
            threadSelections.TryGetValue(e.ThreadId, out var selected)
                ? e with { SelectedToResolve = selected, }
                : e).ToArray();

        return round with
        {
            TriageSummary = summary,
            SelectedVerdict = verdict,
            Findings = updatedFindings,
            ThreadEvaluations = updatedEvaluations,
        };
    }

    private static List<ReviewFinding> MapFindings(IReadOnlyList<TaskReviewFindingPayload>? rawFindings)
    {
        if (rawFindings is null || rawFindings.Count == 0)
        {
            return [];
        }

        var result = new List<ReviewFinding>(rawFindings.Count);
        var seenFingerprints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in rawFindings)
        {
            var severity = ParseSeverity(raw.Severity);
            var side = ParseDiffSide(raw.DiffSide);
            var filePath = raw.FilePath?.Trim() ?? "";
            var title = !string.IsNullOrWhiteSpace(raw.Title)
                ? raw.Title.Trim()
                : TruncateHeadline(raw.Summary);
            var body = raw.Summary?.Trim() ?? "";
            var startLine = raw.StartLine is > 0 ? raw.StartLine : null;
            var endLine = raw.EndLine is > 0 ? raw.EndLine : startLine;
            if (startLine is not null && endLine is not null && endLine < startLine)
            {
                (startLine, endLine) = (endLine, startLine);
            }

            if (side == ReviewDiffSide.General || string.IsNullOrWhiteSpace(filePath) || startLine is null)
            {
                side = string.IsNullOrWhiteSpace(filePath) ? ReviewDiffSide.General : side;
            }

            var fingerprint = !string.IsNullOrWhiteSpace(raw.Fingerprint)
                ? raw.Fingerprint.Trim()
                : ComputeFingerprint(filePath, side, startLine, title);

            if (!seenFingerprints.Add(fingerprint))
            {
                continue;
            }

            var defaultSelected = severity is ReviewFindingSeverity.Blocking or ReviewFindingSeverity.Warning;
            var category = ParseCategory(raw.Category);
            result.Add(new ReviewFinding(
                Id: $"f-{result.Count + 1}-{fingerprint[..Math.Min(8, fingerprint.Length)]}",
                Severity: severity,
                FilePath: filePath,
                Side: side,
                StartLine: startLine,
                EndLine: endLine,
                Title: title,
                Body: body,
                SuggestedFix: string.IsNullOrWhiteSpace(raw.SuggestedFix) ? null : raw.SuggestedFix.Trim(),
                Fingerprint: fingerprint,
                IsSelected: defaultSelected,
                Category: category));
        }

        return result;
    }

    private static List<ReviewThreadEvaluation> MapThreadEvaluations(
        IReadOnlyList<ReviewNativeThread> threads,
        IReadOnlyList<ReviewThreadEvaluationPayload>? rawEvaluations)
    {
        var openThreads = threads.Where(t => t.State == ReviewThreadState.Open).ToArray();
        if (openThreads.Length == 0)
        {
            return [];
        }

        var evalById = (rawEvaluations ?? [])
            .Where(e => !string.IsNullOrWhiteSpace(e.ThreadId))
            .GroupBy(e => e.ThreadId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        var result = new List<ReviewThreadEvaluation>(openThreads.Length);
        foreach (var thread in openThreads)
        {
            var status = ReviewThreadEvaluationStatus.Uncertain;
            var evidence = "No automated evaluation was returned for this thread.";
            if (evalById.TryGetValue(thread.ThreadId, out var raw))
            {
                status = ParseThreadStatus(raw.Status);
                evidence = string.IsNullOrWhiteSpace(raw.EvidenceSummary)
                    ? evidence
                    : raw.EvidenceSummary.Trim();
            }

            // Default-check only Addressed threads authored by the current user/DevAgents.
            var defaultResolve = status == ReviewThreadEvaluationStatus.Addressed && thread.IsAuthoredByCurrentUser;
            result.Add(new ReviewThreadEvaluation(
                thread.ThreadId,
                status,
                evidence,
                SelectedToResolve: defaultResolve));
        }

        return result;
    }

    private static ReviewFindingCategory ParseCategory(string? value)
    {
        return value?.Trim().ToUpperInvariant() switch
        {
            "ARCHITECTURE" or "DESIGN" => ReviewFindingCategory.Architecture,
            "MISSINGREQUIREMENT" or "MISSING_REQUIREMENT" or "REQUIREMENT" or "UNMET" or "INCOMPLETE" =>
                ReviewFindingCategory.MissingRequirement,
            "MISSINGVERIFICATION" or "MISSING_VERIFICATION" or "TEST" or "VERIFICATION" =>
                ReviewFindingCategory.MissingVerification,
            "THREADFOLLOWUP" or "THREAD_FOLLOWUP" or "THREAD" =>
                ReviewFindingCategory.ThreadFollowUp,
            _ => ReviewFindingCategory.CodeDefect,
        };
    }

    private static string[]? NormalizeMissingItems(IReadOnlyList<string>? rawItems)
    {
        if (rawItems is null || rawItems.Count == 0)
        {
            return null;
        }

        var items = rawItems
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return items.Length == 0 ? null : items;
    }

    private static ReviewFindingSeverity ParseSeverity(string? value)
    {
        return value?.Trim().ToUpperInvariant() switch
        {
            "BLOCKING" or "CRITICAL" or "ERROR" => ReviewFindingSeverity.Blocking,
            "WARNING" or "MAJOR" => ReviewFindingSeverity.Warning,
            "NIT" or "MINOR" or "TRIVIAL" => ReviewFindingSeverity.Nit,
            _ => ReviewFindingSeverity.Suggestion,
        };
    }

    private static ReviewDiffSide ParseDiffSide(string? value)
    {
        return value?.Trim().ToUpperInvariant() switch
        {
            "LEFT" or "OLD" => ReviewDiffSide.Left,
            "GENERAL" => ReviewDiffSide.General,
            _ => ReviewDiffSide.Right,
        };
    }

    private static ReviewThreadEvaluationStatus ParseThreadStatus(string? value)
    {
        return value?.Trim().ToUpperInvariant() switch
        {
            "ADDRESSED" or "RESOLVED" or "FIXED" => ReviewThreadEvaluationStatus.Addressed,
            "STILLOPEN" or "STILL_OPEN" or "OPEN" => ReviewThreadEvaluationStatus.StillOpen,
            _ => ReviewThreadEvaluationStatus.Uncertain,
        };
    }

    private static ReviewVerdict MapVerdict(string? value, IReadOnlyList<ReviewFinding> findings)
    {
        var hasBlocking = findings.Any(f => f.Severity == ReviewFindingSeverity.Blocking);
        if (hasBlocking)
        {
            return ReviewVerdict.RequestChanges;
        }

        return value?.Trim().ToUpperInvariant() switch
        {
            "APPROVE" or "APPROVED" => ReviewVerdict.Approve,
            "REQUESTCHANGES" or "REQUEST_CHANGES" or "SLICEREWORK" or "REPLAN" or "ESCALATE" => ReviewVerdict.RequestChanges,
            _ => ReviewVerdict.Comment,
        };
    }

    private static string ComputeFingerprint(string filePath, ReviewDiffSide side, int? startLine, string title)
    {
        var input = string.Create(CultureInfo.InvariantCulture, $"{filePath}|{side}|{startLine ?? 0}|{title}");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input)))[..16];
    }

    private static string TruncateHeadline(string? summary)
    {
        if (string.IsNullOrWhiteSpace(summary))
        {
            return "Review finding";
        }

        var trimmed = summary.Trim().Split('\n')[0].Trim();
        return trimmed.Length <= 80 ? trimmed : $"{trimmed[..77]}...";
    }

    private static string FormatFindingBody(ReviewFinding finding)
    {
        var sb = new StringBuilder();
        var tag = finding.Category == ReviewFindingCategory.CodeDefect
            ? finding.Severity.ToString()
            : $"{finding.Severity} · {finding.Category}";
        sb.Append(CultureInfo.InvariantCulture, $"**[{tag}] {finding.Title}**");
        if (!string.IsNullOrWhiteSpace(finding.EffectiveBody))
        {
            sb.AppendLine()
                .AppendLine()
                .Append(finding.EffectiveBody.Trim());
        }

        if (!string.IsNullOrWhiteSpace(finding.SuggestedFix))
        {
            sb.AppendLine()
                .AppendLine()
                .AppendLine("**Suggested fix:**")
                .AppendLine("```")
                .AppendLine(finding.SuggestedFix.Trim())
                .Append("```");
        }

        return sb.ToString();
    }

    private static string BuildPublicationSummaryBody(
        string summary,
        List<ReviewFinding> generalFindings,
        IReadOnlyList<string>? missingItems)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(summary))
        {
            sb.Append(summary.Trim());
        }

        if (missingItems is { Count: > 0, })
        {
            if (sb.Length > 0)
            {
                sb.AppendLine().AppendLine();
            }

            sb.AppendLine("### Missing / Incomplete Items");
            foreach (var item in missingItems)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"- {item}");
            }
        }

        if (generalFindings.Count > 0)
        {
            if (sb.Length > 0)
            {
                sb.AppendLine().AppendLine();
            }

            sb.AppendLine("### General Notes");
            foreach (var finding in generalFindings)
            {
                var location = "General";
                if (!string.IsNullOrWhiteSpace(finding.FilePath))
                {
                    location = finding.StartLine is { } line
                        ? $"{finding.FilePath}:{line}"
                        : finding.FilePath;
                }

                sb.AppendLine(CultureInfo.InvariantCulture,
                    $"- **[{finding.Severity}] `{location}` — {finding.Title}**: {finding.EffectiveBody}");
                if (!string.IsNullOrWhiteSpace(finding.SuggestedFix))
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"  - Suggested fix: `{finding.SuggestedFix.Trim()}`");
                }
            }
        }

        return sb.Length > 0 ? sb.ToString() : "Reviewed via DevAgents.";
    }

    private static string ShortSha(string sha)
    {
        return sha.Length > 8 ? sha[..8] : sha;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Review published. Worktree cleanup failed for PR #{PullRequestNumber}.")]
    private static partial void LogCleanupFailed(ILogger logger, Exception exception, int pullRequestNumber);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "AI Review failed for PR #{PullRequestNumber} round r{RoundNumber}.")]
    private static partial void LogAiReviewFailed(
        ILogger logger, Exception exception, int pullRequestNumber, int roundNumber);
}