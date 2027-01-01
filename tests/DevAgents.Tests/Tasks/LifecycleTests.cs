// -----------------------------------------------------------------------
// <copyright file="LifecycleTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;
using DevAgents.Application.Tasks;

namespace DevAgents.Tests;

internal sealed class LifecycleTests
{
    [Test]
    public async Task EveryTaskAndReviewTriggerMatchesThePublishedGraphAsync()
    {
        await Assert.That(TaskTransitions.Edges.Count).IsEqualTo(34);
        await Assert.That(TaskTransitions.Edges.Count(edge => edge.Core)).IsEqualTo(15);
        await Assert.That(ReviewTransitions.Edges.Count).IsEqualTo(21);
        await Assert.That(ReviewTransitions.Edges.Count(edge => edge.Core)).IsEqualTo(10);
        await CheckGraphAsync(TaskTransitions.Edges, TaskTransitions.Allows, Lifecycle.Advance).ConfigureAwait(false);
        await CheckGraphAsync(ReviewTransitions.Edges, ReviewTransitions.Allows, Lifecycle.Advance).ConfigureAwait(false);
    }

    [Test]
    public async Task OnlyExplicitRecoveryCanLeaveFailedOrPausedAsync()
    {
        await Assert.That(Lifecycle.Control(TaskDisplayStatus.Failed, TaskControlAction.Start)).IsEqualTo(TaskDisplayStatus.Queued);
        await Assert.That(Lifecycle.Control(TaskDisplayStatus.Paused, TaskControlAction.Start)).IsEqualTo(TaskDisplayStatus.Queued);
        TaskDisplayStatus[] states =
        [
            TaskDisplayStatus.Done, TaskDisplayStatus.Cancelled, TaskDisplayStatus.NeedsInput,
            TaskDisplayStatus.Queued, TaskDisplayStatus.Delivering,
        ];
        foreach (var state in states)
        {
            await Assert.That(() => Lifecycle.Control(state, TaskControlAction.Start)).Throws<InvalidOperationException>();
        }
    }

    [Test]
    public async Task CompletedAttemptsAndDeliveriesAreImmutableAsync()
    {
        foreach (var outcome in Enum.GetValues<TaskWorkflowAttemptState>().Where(state => state != TaskWorkflowAttemptState.Running))
        {
            await Assert.That(Lifecycle.Finish(TaskWorkflowAttemptState.Running, outcome)).IsEqualTo(outcome);
            await Assert.That(() => Lifecycle.Finish(outcome, TaskWorkflowAttemptState.Failed)).Throws<InvalidOperationException>();
        }

        Lifecycle.Prepare(PreparationStatus.Interrupted, PreparationStatus.Preparing);
        Lifecycle.Prepare(PreparationStatus.Preparing, PreparationStatus.Prepared);
        await Assert.That(() => Lifecycle.Prepare(PreparationStatus.Prepared, PreparationStatus.Failed))
            .Throws<InvalidOperationException>();
        DeliveryLifecycle.Check(TaskDeliveryPhases.APPROVED, TaskDeliveryPhases.AWAITING_APPROVAL);
        await Assert.That(() => DeliveryLifecycle.Check(TaskDeliveryPhases.AWAITING_APPROVAL, TaskDeliveryPhases.MERGED))
            .Throws<InvalidOperationException>();
        await Assert.That(() => DeliveryLifecycle.Check(TaskDeliveryPhases.MERGED, TaskDeliveryPhases.IN_PROGRESS))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task DeliveryPhaseNamesMatchPersistedIdentifiersAsync()
    {
        var persisted = typeof(TaskDeliveryPhases).GetFields().Select(field => (string)field.GetRawConstantValue()!);
        await Assert.That(Enum.GetNames<DeliveryPhase>().Order()).IsEquivalentTo(persisted.Order());
    }

    [Test]
    public async Task DeliveryPreservesLegacyRecordsAndRejectsUnknownPhaseChangesAsync()
    {
        DeliveryLifecycle.Check(null, TaskDeliveryPhases.DRAFT_CREATED);
        DeliveryLifecycle.Check("", TaskDeliveryPhases.LOCAL_BRANCH);
        DeliveryLifecycle.Check("FuturePhase", "FuturePhase");
        foreach (var phase in new string?[] { null, "", "1", "approved", " Approved", "Approved,Approved", "FuturePhase", })
        {
            await Assert.That(() => DeliveryLifecycle.Check(TaskDeliveryPhases.AWAITING_APPROVAL, phase))
                .Throws<InvalidOperationException>();
        }

        await Assert.That(() => DeliveryLifecycle.Check("FuturePhase", TaskDeliveryPhases.APPROVED))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task AnalysisGuardsRequireNewEvidenceOrRecoveryAsync()
    {
        var ready = new AnalysisMachine(ManagedIssueAnalysisState.Ready);
        await Assert.That(await ready.CanNeedsInputAsync(false).ConfigureAwait(false)).IsFalse();
        await ready.NeedsInputAsync(true).ConfigureAwait(false);
        await Assert.That(ready.State).IsEqualTo(ManagedIssueAnalysisState.NeedsInput);
        await ready.StaleAsync().ConfigureAwait(false);
        await Assert.That(await ready.CanMissingAsync(false).ConfigureAwait(false)).IsFalse();
        await Assert.That(await ready.CanMissingAsync(true).ConfigureAwait(false)).IsTrue();
        await ready.ReadyAsync(false).ConfigureAwait(false);
        await Assert.That(ready.State).IsEqualTo(ManagedIssueAnalysisState.Ready);
    }

    [Test]
    public async Task ReadRetriesAreBoundedAndNeverRetryLostAuthorityAsync()
    {
        var calls = 0;
        Task<int> Read()
        {
            calls++;
            throw new TimeoutException("snapshot unavailable");
        }

        await Assert.That(() => ReadRetry.ExecuteAsync(Read, CancellationToken.None)).Throws<TimeoutException>();
        await Assert.That(calls).IsEqualTo(3);
        await Assert.That(ReadRetry.IsTransient(new ProviderReadException("revoked", true, true))).IsFalse();
        await Assert.That(ReadRetry.IsTransient(new HttpRequestException("bad input", null, System.Net.HttpStatusCode.BadRequest)))
            .IsFalse();
    }

    private static async Task CheckGraphAsync<T>(
        IReadOnlyList<LifecycleEdge<T>> edges, Func<T, LifecycleTrigger, bool> allows, Func<T, LifecycleTrigger, T> advance)
        where T : struct, Enum
    {
        foreach (var state in Enum.GetValues<T>())
        {
            foreach (var trigger in Enum.GetValues<LifecycleTrigger>())
            {
                if (allows(state, trigger))
                {
                    var result = advance(state, trigger);
                    var edge = edges.Single(item => item.From.Equals(state) && item.Trigger == trigger);
                    await Assert.That(result.Equals(edge.To)).IsTrue();
                }
                else
                {
                    await Assert.That(() => advance(state, trigger)).Throws<InvalidOperationException>();
                }
            }
        }
    }
}