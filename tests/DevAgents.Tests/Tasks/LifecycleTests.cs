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
    public async Task PreparationRefreshPreservesStateWithoutGrantingAnExtraTransitionAsync()
    {
        foreach (var status in Enum.GetValues<PreparationStatus>())
        {
            Lifecycle.Prepare(status, status);
            await Assert.That(PreparationMachine.CanTransition(status, status)).IsFalse();
        }
    }

    [Test]
    public async Task EveryTaskAndReviewTriggerMatchesThePublishedGraphAsync()
    {
        await Assert.That(TaskTransitions.Edges.Count).IsEqualTo(34);
        await Assert.That(TaskTransitions.Edges.Count(edge => edge.Core)).IsEqualTo(15);
        await Assert.That(ReviewTransitions.Edges.Count).IsEqualTo(21);
        await Assert.That(ReviewTransitions.Edges.Count(edge => edge.Core)).IsEqualTo(10);
        await CheckGraphAsync(TaskTransitions.Edges, TaskTransitions.Allows, TaskMachine.GetDestination)
            .ConfigureAwait(false);
        await CheckGraphAsync(ReviewTransitions.Edges, ReviewTransitions.Allows, ReviewMachine.GetDestination)
            .ConfigureAwait(false);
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
        var native = new NativeIssue(1, 1, "Title", null, new("https://example.com/issues/1"), "open", null, [], [], null, default);
        var source = new ObservedIssue(native, "revision", true);
        var definition = new IssueDefinition(1, 1, source.Reference, "Title", "", "", [], [], [], [], [],
            new(default, "main", null, null, null, null, null, null, [], true));
        var missing = new ManagedIssue(1, [source,], []);
        var ready = missing with { Definitions = [definition,], };
        var question = definition with { OpenQuestions = ["Why?",], };
        var needsInput = ready with { Definitions = [question,], };
        var stale = ready with { ObservationStale = true, };
        var unchanged = new AnalysisMachine(ready.AnalysisState) { Previous = ready, Updated = ready, };

        await Assert.That(unchanged.CanFire(ManagedIssueAnalysisState.NeedsInput)).IsFalse();
        Lifecycle.Analyze(ready, ready);
        Lifecycle.Analyze(ready, needsInput);
        Lifecycle.Analyze(needsInput, ready);
        Lifecycle.Analyze(stale, ready);
        Lifecycle.Analyze(ready with { Diagnostic = "Read failed", }, ready);
        Lifecycle.Analyze(missing with { ObservationStale = true, }, missing);
        await Assert.That(() => Lifecycle.Analyze(stale, missing)).Throws<InvalidOperationException>();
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
                var edge = edges.SingleOrDefault(item => item.From.Equals(state) && item.Trigger == trigger);
                await Assert.That(allows(state, trigger)).IsEqualTo(edge is not null);
                if (edge is not null)
                {
                    await Assert.That(advance(state, trigger)).IsEqualTo(edge.To);
                }
                else
                {
                    await Assert.That(() => advance(state, trigger)).Throws<InvalidOperationException>();
                }
            }
        }
    }
}