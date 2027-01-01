// -----------------------------------------------------------------------
// <copyright file="ReviewWorkflowService.Lifecycle.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Reviews;

public sealed partial class ReviewWorkflowService
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(Guid, int), byte> _commands = [];

    private Command Claim(in Guid projectId, int number, bool allowActive = false)
    {
        var key = (projectId, number);
        if (!_commands.TryAdd(key, 0))
        {
            throw new InvalidOperationException("A Review command is already in progress.");
        }

        if (!allowActive && _activeRuns.ContainsKey(key))
        {
            _commands.TryRemove(key, out _);
            throw new InvalidOperationException("The AI Reviewer is still running.");
        }

        return new(this, key);
    }

    private sealed class Command(ReviewWorkflowService owner, (Guid, int) key) : IDisposable
    {
        public void Dispose()
        {
            owner._commands.TryRemove(key, out _);
        }
    }

    private static ReviewRoundStage Advance(ReviewRoundStage? current, LifecycleTrigger trigger)
    {
        var status = ReviewTransitions.Status(current);

        // A manually synchronized snapshot can be triaged without an AI run.
        if (current == ReviewRoundStage.Synced && trigger == LifecycleTrigger.Publish)
        {
            status = ReviewMachine.GetDestination(status, LifecycleTrigger.FinishReview);
        }

        return ToRoundStage(ReviewMachine.GetDestination(status, trigger));
    }

    private static ReviewRoundStage ToRoundStage(ReviewExecutionStatus status)
    {
        return status switch
        {
            ReviewExecutionStatus.Queued => ReviewRoundStage.Queued,
            ReviewExecutionStatus.Running => ReviewRoundStage.RunningAiReview,
            ReviewExecutionStatus.ReadyForTriage => ReviewRoundStage.Triage,
            ReviewExecutionStatus.Publishing => ReviewRoundStage.Publishing,
            ReviewExecutionStatus.Published => ReviewRoundStage.Published,
            ReviewExecutionStatus.Failed => ReviewRoundStage.Failed,
            ReviewExecutionStatus.Cancelled => ReviewRoundStage.Cancelled,
            ReviewExecutionStatus.Paused => ReviewRoundStage.Paused,
            _ => throw new InvalidOperationException("A Review round cannot return to Idle."),
        };
    }

    private static ReviewRoundStage QueueStage(ReviewRoundStage? current)
    {
        var status = ReviewTransitions.Status(current);
        return status == ReviewExecutionStatus.Queued
            ? ReviewRoundStage.Queued
            : Advance(current, ReviewTransitions.StartTrigger(status)
                ?? throw new InvalidOperationException($"Cannot queue a Review while {status}."));
    }

    private async Task<ReviewWorkspaceState> PublicationFailedAsync(Guid projectId, string checkout, RepositoryIdentity project,
        ReviewWorkspaceState state, ReviewRound round, string reason)
    {
        var failed = round with
        {
            Stage = Advance(round.Stage, LifecycleTrigger.Fail),
            UpdatedAt = _time.GetUtcNow(),
            Diagnostic = $"Publication outcome unknown. Check the remote Review before publishing again. {reason}",
        };
        state = ReplaceRound(state, failed);
        await _repository.SaveAsync(projectId, project, checkout, state, CancellationToken.None).ConfigureAwait(false);
        PublishSummary(projectId, project, state.NativePullRequestNumber, state.ExecutionStatus, failed.RoundNumber,
            failed.Diagnostic, !string.IsNullOrWhiteSpace(failed.WorktreePath));
        return state;
    }
}