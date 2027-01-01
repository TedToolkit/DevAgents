// -----------------------------------------------------------------------
// <copyright file="BulkActionEligibilityTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.BulkActions;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Tests;

internal sealed class BulkActionEligibilityTests
{
    private static readonly RepositoryIdentity _first = new(RepositoryPlatform.GitHub, new Uri("https://api.github.com"), 1);

    private static readonly RepositoryIdentity _second = _first with { RepositoryId = 2, };

    [Test]
    [Arguments(BulkOperation.TaskStartOrQueue, "1")]
    [Arguments(BulkOperation.TaskPause, "2,3")]
    [Arguments(BulkOperation.TaskValidate, "1,2,3")]
    [Arguments(BulkOperation.TaskCancel, "1,2,3")]
    public async Task TaskActionsRespectIndividualWorkflowStatesAsync(BulkOperation operation, string eligible)
    {
        var previews = Preview(
            new(BulkTargetKind.Task, _first, 1, TaskStatus: TaskDisplayStatus.Backlog),
            new(BulkTargetKind.Task, _first, 2, TaskStatus: TaskDisplayStatus.Running),
            new(BulkTargetKind.Task, _first, 3, TaskStatus: TaskDisplayStatus.Queued),
            new(BulkTargetKind.Task, _first, 4, TaskStatus: TaskDisplayStatus.Done));

        BulkOperation[] operations =
            [BulkOperation.TaskStartOrQueue, BulkOperation.TaskPause, BulkOperation.TaskValidate, BulkOperation.TaskCancel,];
        await Assert.That(previews.Select(p => p.Operation).ToArray()).IsEquivalentTo(operations);
        await AssertDecisionsAsync(previews.Single(p => p.Operation == operation), 4, eligible).ConfigureAwait(false);
    }

    [Test]
    public async Task StartRejectsUnconfirmedDefinitionsAndCancelledPrerequisitesAsync()
    {
        var ready = new BulkActionTarget(BulkTargetKind.Task, _first, 1, TaskStatus: TaskDisplayStatus.Backlog);
        var previews = Preview(ready, ready with { Number = 2, HasConfirmationItems = true, },
            ready with { Number = 3, HasCancelledPrerequisites = true, });

        await Assert.That(previews.Any(p => p.Operation == BulkOperation.TaskStartOrQueue)).IsTrue();
        await AssertDecisionsAsync(previews.Single(p => p.Operation == BulkOperation.TaskStartOrQueue), 3, "1").ConfigureAwait(false);
    }

    [Test]
    [Arguments(BulkOperation.ReviewStart, "1,4")]
    [Arguments(BulkOperation.ReviewPause, "2,3")]
    [Arguments(BulkOperation.ReviewSyncSnapshot, "1,4")]
    [Arguments(BulkOperation.ReviewCancel, "2,3,4")]
    public async Task ReviewActionsDistinguishActiveIdleAndPausedReviewsAsync(BulkOperation operation, string eligible)
    {
        var previews = Preview(
            new(BulkTargetKind.Review, _first, 1, ReviewStatus: ReviewExecutionStatus.Idle),
            new(BulkTargetKind.Review, _first, 2, ReviewStatus: ReviewExecutionStatus.Running),
            new(BulkTargetKind.Review, _first, 3, ReviewStatus: ReviewExecutionStatus.Queued),
            new(BulkTargetKind.Review, _first, 4, ReviewStatus: ReviewExecutionStatus.Paused));

        BulkOperation[] operations =
            [BulkOperation.ReviewStart, BulkOperation.ReviewPause, BulkOperation.ReviewSyncSnapshot, BulkOperation.ReviewCancel,];
        await Assert.That(previews.Select(p => p.Operation).ToArray()).IsEquivalentTo(operations);
        await AssertDecisionsAsync(previews.Single(p => p.Operation == operation), 4, eligible).ConfigureAwait(false);
    }

    [Test]
    [Arguments(BulkOperation.IssuePrepareOnly)]
    [Arguments(BulkOperation.IssuePrepareAndQueue)]
    public async Task PreparationRetainsOwningProjectAndEffectiveBranchAsync(BulkOperation operation)
    {
        var issue = new BulkActionTarget(BulkTargetKind.Issue, _first, 7, DefaultBranch: "main");
        var previews = Preview(issue, issue with { TargetBranch = "main", },
            issue with { Project = _second, }, issue with { Number = 8, TargetBranch = "release", },
            issue with { Number = 9, });

        await Assert.That(previews.Select(p => p.Operation).ToArray())
            .IsEquivalentTo([BulkOperation.IssuePrepareOnly, BulkOperation.IssuePrepareAndQueue,]);
        var preview = previews.Single(p => p.Operation == operation);
        await Assert.That(preview.SelectedCount).IsEqualTo(4);
        await Assert.That(preview.EligibleCount).IsEqualTo(4);
        await Assert.That(preview.IneligibleCount).IsEqualTo(0);
        await Assert.That(preview.IsEnabled).IsTrue();
        (RepositoryIdentity Project, long Number, string? EffectiveTargetBranch)[] expected =
            [(_first, 7, "main"), (_second, 7, "main"), (_first, 8, "release"), (_first, 9, "main"),];
        await Assert.That(preview.Items.Where(i => i.IsEligible)
            .Select(i => (i.Project, i.Number, i.EffectiveTargetBranch)).ToArray())
            .IsEquivalentTo(expected);
    }

    [Test]
    [Arguments(BulkTargetKind.Task, BulkOperation.TaskPause)]
    [Arguments(BulkTargetKind.Review, BulkOperation.ReviewPause)]
    public async Task PauseWithoutActiveTargetsExplainsWhyDispatchIsDisabledAsync(BulkTargetKind kind, BulkOperation operation)
    {
        var inactive = kind == BulkTargetKind.Task
            ? new BulkActionTarget(kind, _first, 7, TaskStatus: TaskDisplayStatus.Backlog)
            : new BulkActionTarget(kind, _first, 7, ReviewStatus: ReviewExecutionStatus.Idle);
        var previews = Preview(inactive, inactive with { }, inactive with { Project = _second, });
        await Assert.That(previews.Any(p => p.Operation == operation)).IsTrue();
        var pause = previews.Single(p => p.Operation == operation);
        await AssertDecisionsAsync(pause, 2, "").ConfigureAwait(false);
        await Assert.That(string.IsNullOrWhiteSpace(pause.DisabledReason)).IsFalse();
        await Assert.That(pause.Items.Select(i => i.Project).ToArray()).IsEquivalentTo([_first, _second,]);
    }

    private static async Task AssertDecisionsAsync(BulkActionPreview preview, int selected, string eligible)
    {
        var count = eligible.Split(',', StringSplitOptions.RemoveEmptyEntries).Length;
        await Assert.That(preview.SelectedCount).IsEqualTo(selected);
        await Assert.That(preview.EligibleCount).IsEqualTo(count);
        await Assert.That(preview.IneligibleCount).IsEqualTo(selected - count);
        await Assert.That(preview.IsEnabled).IsEqualTo(count > 0);
        await Assert.That(preview.Items.Count).IsEqualTo(selected);
        await Assert.That(preview.Items.Select(i => (i.Project, i.Number)).Distinct().Count()).IsEqualTo(selected);
        await Assert.That(string.Join(",", preview.Items.Where(i => i.IsEligible).Select(i => i.Number).Order()))
            .IsEqualTo(eligible);
        await Assert.That(preview.Items.All(i => i.IsEligible || !string.IsNullOrWhiteSpace(i.Reason))).IsTrue();
        if (preview.Operation is not (BulkOperation.TaskCancel or BulkOperation.ReviewCancel))
        {
            return;
        }

        await Assert.That(preview.RequiresConfirmation).IsTrue();
    }

    private static IReadOnlyList<BulkActionPreview> Preview(params BulkActionTarget[] targets)
    {
        return new BulkActionService().Preview(targets);
    }
}