// -----------------------------------------------------------------------
// <copyright file="BulkActionExecutionTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;

using DevAgents.Application.BulkActions;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Tests;

internal sealed class BulkActionExecutionTests
{
    private static readonly RepositoryIdentity _gitHub = new(RepositoryPlatform.GitHub, new Uri("https://api.github.com"), 1);

    private static readonly RepositoryIdentity _gitLab = new(RepositoryPlatform.GitLab, new Uri("https://gitlab.com"), 1);

    [Test]
    public async Task IssuePreviewChecksSourceAndPreparationStateAsync()
    {
        var source = IssueTarget(1);
        var preview = new BulkActionService().Preview([
            source with { Issue = source.Issue! with { State = "closed", }, },
            IssueTarget(2) with { SyncState = IssueSyncState.Stale, },
            IssueTarget(3) with { Issue = null, },
            IssueTarget(4) with { IsPreparing = true, },
            IssueTarget(5) with { HasTaskCoverage = true, },
            IssueTarget(6) with { IsStartupPreview = true, },
        ]);
        foreach (var action in preview)
        {
            await Assert.That(action.EligibleCount).IsEqualTo(0);
            await Assert.That(action.Items.Select(item => item.Reason!).ToArray()).IsEquivalentTo([
                BulkReason.CLOSED, BulkReason.REFRESH, BulkReason.UNAVAILABLE,
                BulkReason.PREPARING, BulkReason.COVERED, BulkReason.LOADING,
            ]);
        }
    }

    [Test]
    public async Task MergeSkipsEntireGroupWhenOneIssueIsAlreadyPreparingAsync()
    {
        var workflow = new Workflow();
        var queued = IssueTarget(1) with { IsPreparing = true, Granularity = TaskPreparationGranularity.MergeIntoOne, };
        var available = IssueTarget(2) with { Granularity = TaskPreparationGranularity.MergeIntoOne, };
        var preview = workflow.Select(BulkOperation.IssuePrepareOnly, queued, available);
        await Assert.That(preview.EligibleCount).IsEqualTo(0);
        await Assert.That(preview.DisabledReason).IsEqualTo(BulkReason.PREPARING);
        var results = await workflow.ExecuteAsync(preview).ConfigureAwait(false);
        await Assert.That(results.Count(item => item.Outcome == BulkActionOutcome.Skipped)).IsEqualTo(2);
        await Assert.That(workflow.Calls.Count).IsEqualTo(0);
    }

    private static BulkActionTarget IssueTarget(int number)
    {
        var issue = new NativeIssue(number, number, "Issue", null, _gitHub.ApiBaseUri, "open", null,
            [], [], null, DateTimeOffset.UnixEpoch);
        return new(BulkTargetKind.Issue, _gitHub, number, DefaultBranch: "main", EntityId: number,
            Issue: issue, IssueRevision: "original");
    }

    [Test]
    public async Task QueueAcceptanceAndIsolatedFailureAccountForEverySelectedTaskAsync()
    {
        var workflow = new Workflow();
        var targets = Enumerable.Range(1, 10).Select(i => Job(i, i <= 7 ? TaskDisplayStatus.Backlog : TaskDisplayStatus.Running)).ToArray();
        var preview = workflow.Select(BulkOperation.TaskStartOrQueue, targets);
        await Assert.That(preview.EligibleCount).IsEqualTo(7);
        workflow.Accept = target => target.Number == 3
            ? Task.FromException(new InvalidOperationException("Queue rejected"))
            : Task.CompletedTask;

        var results = await workflow.ExecuteAsync(preview).ConfigureAwait(false);

        await Assert.That(results.Select(item => item.Target.Number).Order().ToArray())
            .IsEquivalentTo(Enumerable.Range(1, 10).Select(i => (long)i).ToArray());
        await Assert.That(results.Count(item => item.Outcome == BulkActionOutcome.Succeeded)).IsEqualTo(6);
        await Assert.That(results.Single(item => item.Outcome == BulkActionOutcome.Failed).Target.Number).IsEqualTo(3L);
        await Assert.That(results.Where(item => item.Outcome == BulkActionOutcome.Skipped)
            .Select(item => item.Target.Number).ToArray()).IsEquivalentTo([8L, 9L, 10L,]);
        await Assert.That(results.All(item => item.Outcome == BulkActionOutcome.Succeeded
            || !string.IsNullOrWhiteSpace(item.Reason))).IsTrue();
        await Assert.That(workflow.Reports.Any(p => p.Succeeded + p.Failed + p.Skipped is > 0 and < 10)).IsTrue();
        await Assert.That(workflow.Reports.Last()).IsEqualTo(new BulkActionProgress(preview.Operation, 10, 6, 1, 3));
    }

    [Test]
    [Arguments(BulkOperation.TaskStartOrQueue, 1)]
    [Arguments(BulkOperation.TaskPause, 2)]
    [Arguments(BulkOperation.TaskValidate, 3)]
    [Arguments(BulkOperation.ReviewStart, 1)]
    [Arguments(BulkOperation.ReviewPause, 2)]
    [Arguments(BulkOperation.ReviewSyncSnapshot, 1)]
    public async Task MixedStatesDispatchOnlyTheRequestedOperationAsync(BulkOperation operation, int eligibleRows)
    {
        var workflow = new Workflow();
        var review = operation is BulkOperation.ReviewStart or BulkOperation.ReviewPause or BulkOperation.ReviewSyncSnapshot;
        var inactive = review ? Review(1, ReviewExecutionStatus.Idle) : Job(1, TaskDisplayStatus.Backlog);
        var active = review ? Review(2, ReviewExecutionStatus.Running) : Job(2, TaskDisplayStatus.Running);
        var preview = workflow.Select(operation, inactive, active);
        var results = await workflow.ExecuteAsync(preview).ConfigureAwait(false);
        var expected = new[] { inactive, active, }.Where(t => eligibleRows == 3 || t.Number == eligibleRows).ToArray();

        await Assert.That(workflow.Calls.SelectMany(c => c.Items).Select(i => i.Target).ToArray()).IsEquivalentTo(expected);
        await Assert.That(workflow.Calls.All(c => c.Operation == operation)).IsTrue();
        await Assert.That(results.Where(i => i.Outcome == BulkActionOutcome.Succeeded).Select(i => i.Target).ToArray())
            .IsEquivalentTo(expected);
    }

    [Test]
    public async Task SnapshotSyncRejectsActiveReviewsAndRechecksBeforeDispatchAsync()
    {
        var workflow = new Workflow();
        const BulkOperation operation = BulkOperation.ReviewSyncSnapshot;
        var active = workflow.Select(operation, Review(1, ReviewExecutionStatus.Running), Review(2, ReviewExecutionStatus.Queued));
        await Assert.That(active.EligibleCount).IsEqualTo(0);
        await Assert.That(active.DisabledReason).IsEqualTo(BulkReason.STATE);

        var preview = workflow.Select(operation, Review(1, ReviewExecutionStatus.Idle));
        await Assert.That(preview.EligibleCount).IsEqualTo(1);
        workflow.Refresh = target => target with { ReviewStatus = ReviewExecutionStatus.Running, };
        var results = await workflow.ExecuteAsync(preview).ConfigureAwait(false);
        await Assert.That(results.Single().Outcome).IsEqualTo(BulkActionOutcome.Skipped);
        await Assert.That(string.IsNullOrWhiteSpace(results.Single().Reason)).IsFalse();
        await Assert.That(workflow.Calls.IsEmpty).IsTrue();
    }

    [Test]
    [Arguments(BulkOperation.TaskCancel)]
    [Arguments(BulkOperation.ReviewCancel)]
    public async Task CancellationUsesOnlyConfirmedStillEligibleIdentitiesAsync(BulkOperation operation)
    {
        var workflow = new Workflow();
        var task = operation == BulkOperation.TaskCancel;
        var first = task ? Job(1, TaskDisplayStatus.Running) : Review(1, ReviewExecutionStatus.Running);
        var other = first with { Project = _gitLab, };
        var stale = first with { Number = 2, };
        var inactive = task ? Job(3, TaskDisplayStatus.Done) : Review(3, ReviewExecutionStatus.Idle);
        var preview = workflow.Select(operation, first, other, first with { }, stale, inactive);
        await Assert.That(preview.RequiresConfirmation).IsTrue();
        await Assert.That(preview.EligibleCount).IsEqualTo(3);
        _ = await workflow.ExecuteAsync(preview, false).ConfigureAwait(false);
        await Assert.That(workflow.Calls.IsEmpty).IsTrue();

        workflow.Refresh = target => target.Number switch
        {
            2 => inactive with { Number = 2, },
            3 => first with { Number = 3, },
            _ => target,
        };
        var results = await workflow.ExecuteAsync(preview).ConfigureAwait(false);
        await Assert.That(workflow.Calls.SelectMany(c => c.Items).Select(i => i.Target).ToArray())
            .IsEquivalentTo([first, other,]);
        await Assert.That(workflow.Calls.All(c => c.Operation == operation)).IsTrue();
        await Assert.That(results.Count(i => i.Outcome == BulkActionOutcome.Skipped && !string.IsNullOrWhiteSpace(i.Reason)))
            .IsEqualTo(2);
    }

    [Test]
    public async Task DisabledPauseSkipsEveryTargetWithoutDispatchAsync()
    {
        var workflow = new Workflow();
        var preview = workflow.Select(BulkOperation.TaskPause, Job(1, TaskDisplayStatus.Backlog));
        await Assert.That(preview.IsEnabled).IsFalse();
        await Assert.That(string.IsNullOrWhiteSpace(preview.DisabledReason)).IsFalse();
        var results = await workflow.ExecuteAsync(preview).ConfigureAwait(false);
        await Assert.That(workflow.Calls.IsEmpty).IsTrue();
        await Assert.That(results.Count(i => i.Outcome == BulkActionOutcome.Skipped && !string.IsNullOrWhiteSpace(i.Reason)))
            .IsEqualTo(1);
    }

    [Test]
    public async Task RechecksPrerequisitesAndAuthorizationBeforeStartingAsync()
    {
        var workflow = new Workflow()
        {
            Refresh = target => target.Number switch
            {
                1 => target with { HasCancelledPrerequisites = true, },
                2 => target with { HasConfirmationItems = true, },
                3 => throw new UnauthorizedAccessException("Access revoked"),
                _ => target,
            },
        };
        var preview = workflow.Select(BulkOperation.TaskStartOrQueue,
            Enumerable.Range(1, 4).Select(i => Job(i, TaskDisplayStatus.Backlog)).ToArray());
        var results = await workflow.ExecuteAsync(preview).ConfigureAwait(false);
        await Assert.That(workflow.Calls.SelectMany(c => c.Items).Select(i => i.Number).ToArray()).IsEquivalentTo([4L,]);
        await Assert.That(results.Count(i => i.Outcome != BulkActionOutcome.Succeeded && !string.IsNullOrWhiteSpace(i.Reason)))
            .IsEqualTo(3);
    }

    [Test]
    [Arguments(BulkOperation.IssuePrepareOnly)]
    [Arguments(BulkOperation.IssuePrepareAndQueue)]
    public async Task PreparationGroupsByOwnerAndResolvedBranchAsync(BulkOperation operation)
    {
        var workflow = new Workflow();
        var issue = new BulkActionTarget(BulkTargetKind.Issue, _gitHub, 7, DefaultBranch: "main");
        var preview = workflow.Select(operation, issue, issue with { }, issue with { Project = _gitLab, },
            issue with { Number = 8, TargetBranch = "release", }, issue with { Number = 9, TargetBranch = "main", });
        var results = await workflow.ExecuteAsync(preview).ConfigureAwait(false);

        await Assert.That(results.Count(i => i.Outcome == BulkActionOutcome.Succeeded)).IsEqualTo(4);
        await Assert.That(workflow.Calls.All(c => c.Operation == operation)).IsTrue();
        (RepositoryIdentity Project, string? Branch, string Numbers)[] expected =
            [(_gitHub, "main", "7,9"), (_gitHub, "release", "8"), (_gitLab, "main", "7"),];
        await Assert.That(workflow.Calls.Select(c => (c.Items.Select(i => i.Project).Distinct().Single(),
            c.Items.Select(i => i.EffectiveTargetBranch).Distinct().Single(),
            string.Join(",", c.Items.Select(i => i.Number).Order()))).ToArray())
            .IsEquivalentTo(expected);
    }

    [Test]
    public async Task PendingStartFreezesSelectionAndSuppressesDuplicateRequestsAsync()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var workflow = new Workflow()
        {
            Accept = _ =>
            {
                entered.TrySetResult();
                return gate.Task;
            },
        };
        var rows = Enumerable.Range(1, 100).Select(i => Job(i, TaskDisplayStatus.Backlog)).ToArray();
        var preview = workflow.Select(BulkOperation.TaskStartOrQueue, rows);
        var pending = workflow.ExecuteAsync(preview);
        Task<IReadOnlyList<BulkActionItemResult>> duplicate;
        try
        {
            var timeout = Task.Delay(TimeSpan.FromSeconds(5), CancellationToken.None);
            var first = await Task.WhenAny(entered.Task, pending, timeout).ConfigureAwait(false);
            await Assert.That(first == entered.Task).IsTrue();
            await Assert.That(pending.IsCompleted).IsFalse();
            rows[99] = Job(101, TaskDisplayStatus.Backlog);
            duplicate = workflow.ExecuteAsync(preview);
            await Assert.That(workflow.Calls.Count < 100).IsTrue();
        }
        finally
        {
            gate.TrySetResult();
        }

        await Task.WhenAll(pending, duplicate).WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(workflow.Calls.SelectMany(c => c.Items).Select(i => i.Number).ToArray())
            .IsEquivalentTo(Enumerable.Range(1, 100).Select(i => (long)i).ToArray());
    }

    private static BulkActionTarget Job(long number, TaskDisplayStatus status)
    {
        return new(BulkTargetKind.Task, _gitHub, number, TaskStatus: status);
    }

    private static BulkActionTarget Review(long number, ReviewExecutionStatus status)
    {
        return new(BulkTargetKind.Review, _gitHub, number, ReviewStatus: status);
    }

    private sealed class Workflow : IProgress<BulkActionProgress>
    {
        private readonly BulkActionService _service = new();

        public ConcurrentQueue<(BulkOperation Operation, BulkActionDecision[] Items)> Calls { get; } = [];

        public ConcurrentQueue<BulkActionProgress> Reports { get; } = [];

        public Func<BulkActionTarget, BulkActionTarget> Refresh { get; set; } = target => target;

        public Func<BulkActionTarget, Task> Accept { get; set; } = _ => Task.CompletedTask;

        public void Report(BulkActionProgress value)
        {
            Reports.Enqueue(value);
        }

        public BulkActionPreview Select(BulkOperation operation, params BulkActionTarget[] targets)
        {
            return _service.Preview(targets).Single(p => p.Operation == operation);
        }

        public Task<IReadOnlyList<BulkActionItemResult>> ExecuteAsync(BulkActionPreview preview, bool confirmed = true)
        {
            return _service.ExecuteAsync(preview, confirmed, (target, _) => Task.FromResult(Refresh(target)),
                DispatchAsync, this, CancellationToken.None);
        }

        private async Task<IReadOnlyList<BulkActionItemResult>> DispatchAsync(BulkOperation operation,
            IReadOnlyList<BulkActionDecision> items, CancellationToken cancellationToken)
        {
            Calls.Enqueue((operation, items.ToArray()));
            var results = new List<BulkActionItemResult>();
            foreach (var item in items)
            {
                await Accept(item.Target).WaitAsync(cancellationToken).ConfigureAwait(false);
                results.Add(new(item.Target, BulkActionOutcome.Succeeded, null));
            }

            return results;
        }
    }
}