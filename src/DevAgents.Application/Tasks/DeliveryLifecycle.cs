// -----------------------------------------------------------------------
// <copyright file="DeliveryLifecycle.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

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
        if (phase is null)
        {
            throw new InvalidOperationException("Cannot discard an active delivery phase.");
        }

        // Persisted names are exact. TryParse alone also accepts numbers, whitespace and comma-separated names.
        return Enum.TryParse<DeliveryPhase>(phase, out var value) && Enum.GetName(value) == phase
            ? value
            : throw new InvalidOperationException($"Unknown delivery phase {phase}.");
    }
}