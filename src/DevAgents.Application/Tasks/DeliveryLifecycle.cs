// -----------------------------------------------------------------------
// <copyright file="DeliveryLifecycle.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using static DevAgents.Application.Contracts.Dtos.TaskDeliveryPhases;

namespace DevAgents.Application.Tasks;

internal static class DeliveryLifecycle
{
    internal static void Check(string? current, string? next)
    {
        // Unphased legacy records acquire their first phase when next observed.
        if (current == next || string.IsNullOrEmpty(current))
        {
            return;
        }

        var machine = new DeliveryMachine(Parse(current));
        Lifecycle.Complete(Parse(next) switch
        {
            DeliveryPhase.AwaitingApproval => machine.AwaitingApprovalAsync(),
            DeliveryPhase.Approved => machine.ApprovedAsync(),
            DeliveryPhase.InProgress => machine.InProgressAsync(),
            DeliveryPhase.LocalBranch => machine.LocalBranchAsync(),
            DeliveryPhase.DraftCreated => machine.DraftCreatedAsync(),
            DeliveryPhase.QueuedForIntegration => machine.QueuedForIntegrationAsync(),
            DeliveryPhase.Integrating => machine.IntegratingAsync(),
            DeliveryPhase.WaitingForChecks => machine.WaitingForChecksAsync(),
            DeliveryPhase.ReadyForReview => machine.ReadyForReviewAsync(),
            DeliveryPhase.Merged => machine.MergedAsync(),
            DeliveryPhase.DeliveredDirect => machine.DeliveredDirectAsync(),
            DeliveryPhase.DeliveredLocal => machine.DeliveredLocalAsync(),
            DeliveryPhase.CompletedInvestigation => machine.CompletedInvestigationAsync(),
            DeliveryPhase.ConflictRework => machine.ConflictReworkAsync(),
            DeliveryPhase.FunctionalConflictEscalated => machine.FunctionalConflictEscalatedAsync(),
            DeliveryPhase.ClosedUnmerged => machine.ClosedUnmergedAsync(),
            DeliveryPhase.MergeBlocked => machine.MergeBlockedAsync(),
            _ => throw new InvalidOperationException($"Invalid delivery phase {next}."),
        });
    }

    private static DeliveryPhase Parse(string? phase)
    {
        // Only accept the exact persisted identifiers. Enum parsing also accepts numeric values.
        return phase switch
        {
            AWAITING_APPROVAL => DeliveryPhase.AwaitingApproval,
            APPROVED => DeliveryPhase.Approved,
            IN_PROGRESS => DeliveryPhase.InProgress,
            LOCAL_BRANCH => DeliveryPhase.LocalBranch,
            DRAFT_CREATED => DeliveryPhase.DraftCreated,
            QUEUED_FOR_INTEGRATION => DeliveryPhase.QueuedForIntegration,
            INTEGRATING => DeliveryPhase.Integrating,
            WAITING_FOR_CHECKS => DeliveryPhase.WaitingForChecks,
            READY_FOR_REVIEW => DeliveryPhase.ReadyForReview,
            MERGED => DeliveryPhase.Merged,
            DELIVERED_DIRECT => DeliveryPhase.DeliveredDirect,
            DELIVERED_LOCAL => DeliveryPhase.DeliveredLocal,
            COMPLETED_INVESTIGATION => DeliveryPhase.CompletedInvestigation,
            CONFLICT_REWORK => DeliveryPhase.ConflictRework,
            FUNCTIONAL_CONFLICT_ESCALATED => DeliveryPhase.FunctionalConflictEscalated,
            CLOSED_UNMERGED => DeliveryPhase.ClosedUnmerged,
            MERGE_BLOCKED => DeliveryPhase.MergeBlocked,
            null => throw new InvalidOperationException("Cannot discard an active delivery phase."),
            _ => throw new InvalidOperationException($"Unknown delivery phase {phase}."),
        };
    }
}